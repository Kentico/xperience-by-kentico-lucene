using CMS.Core;
using CMS.Tests;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Store;
using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;

using IODirectory = System.IO.Directory;
using IOPath = System.IO.Path;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Tests <see cref="GenerationStorageStrategy"/> against real folders on disk, including the folder states
/// left behind by a rebuild racing a search (a published index next to a stray, unpublished taxonomy).
/// </summary>
[TestFixture]
public class GenerationStorageStrategyTests : UnitTests
{
    private const LuceneVersion Version = LuceneVersion.LUCENE_48;

    private string tempRoot = null!;
    private string indexRoot = null!;
    private GenerationStorageStrategy strategy = null!;


    [SetUp]
    public void SetUp()
    {
        tempRoot = IOPath.Combine(IOPath.GetTempPath(), "lucene-generation-tests", Guid.NewGuid().ToString("N"));
        indexRoot = IOPath.Combine(tempRoot, "LuceneSearch", "TestIndex").Replace(IOPath.DirectorySeparatorChar, '/');
        IODirectory.CreateDirectory(tempRoot);

        // The lock files go to a separate content root, as they do in the application.
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(IOPath.Combine(tempRoot, "content"));

        strategy = new GenerationStorageStrategy(Substitute.For<IEventLogService>(), environment);
        AnalyzerStorage.SetAnalyzerLuceneVersion(Version);
    }


    [TearDown]
    public void TearDown()
    {
        try
        {
            IODirectory.Delete(tempRoot, true);
        }
        catch (IOException)
        {
            // best effort
        }
    }


    // ---- Folder lookup ----

    [Test]
    public void GetExistingIndices_PublishedIndexWithBothTaxonomies_PairsPublishedTaxonomy()
    {
        // The exact folder state observed after rapid rebuilds: "p_False_taxonomy" sorts first.
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False_taxonomy");

        var indices = strategy.GetExistingIndices(indexRoot).ToList();

        Assert.That(indices, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(indices[0].IsPublished, Is.True);
            Assert.That(indices[0].Path, Does.EndWith("i-g0000001-p_True"));
            Assert.That(indices[0].TaxonomyPath, Does.EndWith("i-g0000001-p_True_taxonomy"));
        });
    }


    [Test]
    public void GetExistingIndices_PublishedIndexWithOnlyUnpublishedTaxonomy_NeverPairsUnpublishedTaxonomy()
    {
        // The transient state the old publish order (index first, taxonomy second) exposed to readers.
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_False_taxonomy");

        var index = strategy.GetExistingIndices(indexRoot).Single();

        Assert.Multiple(() =>
        {
            Assert.That(index.IsPublished, Is.True);
            Assert.That(index.TaxonomyPath, Does.EndWith("i-g0000001-p_True_taxonomy"));
        });
    }


    [Test]
    public void GetExistingIndices_UnpublishedIndexWithOnlyPublishedTaxonomy_PairsUnpublishedTaxonomy()
    {
        // A stray published taxonomy must not receive the writes of the generation being rebuilt.
        CreateFolder("i-g0000001-p_False");
        CreateFolder("i-g0000001-p_True_taxonomy");

        var index = strategy.GetExistingIndices(indexRoot).Single();

        Assert.Multiple(() =>
        {
            Assert.That(index.IsPublished, Is.False);
            Assert.That(index.TaxonomyPath, Does.EndWith("i-g0000001-p_False_taxonomy"));
        });
    }


    [Test]
    public void GetExistingIndices_PublishedAndUnpublishedIndexOfSameGeneration_ListsUnpublishedFirst()
    {
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False");
        CreateFolder("i-g0000001-p_False_taxonomy");

        var indices = strategy.GetExistingIndices(indexRoot).ToList();

        Assert.That(indices, Has.Count.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(indices.MaxBy(x => x.Generation)!.IsPublished, Is.False);
            Assert.That(indices.Single(x => x.IsPublished).TaxonomyPath, Does.EndWith("i-g0000001-p_True_taxonomy"));
            Assert.That(indices.Single(x => !x.IsPublished).TaxonomyPath, Does.EndWith("i-g0000001-p_False_taxonomy"));
        });
    }


    [Test]
    public void GetExistingIndices_OnlyTaxonomyFolders_ReturnsNothing()
    {
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False_taxonomy");

        Assert.That(strategy.GetExistingIndices(indexRoot), Is.Empty);
    }


    // ---- Removal ----

    [Test]
    public void ScheduleRemoval_RemovesAllFoldersOfGenerationIncludingStrayTaxonomy()
    {
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False_taxonomy");
        CreateFolder("i-g0000002-p_True");
        CreateFolder("i-g0000002-p_True_taxonomy");

        var generation1 = strategy.GetExistingIndices(indexRoot).Single(x => x.Generation == 1);

        bool removed = strategy.ScheduleRemoval(generation1);

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.True);
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000002-p_True", "i-g0000002-p_True_taxonomy" }));
        });
    }


    [Test]
    public void ScheduleRemoval_KeepsTaxonomyOfOtherFlagWhoseIndexStillExists()
    {
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False");
        CreateFolder("i-g0000001-p_False_taxonomy");

        var published = strategy.GetExistingIndices(indexRoot).Single(x => x.IsPublished);

        strategy.ScheduleRemoval(published);

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_False", "i-g0000001-p_False_taxonomy" }));
    }


    [Test]
    public void ScheduleRemoval_TrashFolderOfSameGenerationAlreadyExists_StillRemoves()
    {
        // A trashed folder whose deletion failed (still locked) must not block the next removal.
        CreateFolder(".trash/0000001");
        CreateFolder(".trash/0000001_taxon");
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");

        bool removed = strategy.ScheduleRemoval(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.True);
            Assert.That(GenerationFolders(), Is.Empty);
        });
    }


    [Test]
    public void EnforceRetentionPolicy_ObservedBrokenState_ClearsEveryFolderSoNextRebuildStartsClean()
    {
        CreateFolder("i-g0000001-p_True");
        CreateFolder("i-g0000001-p_True_taxonomy");
        CreateFolder("i-g0000001-p_False_taxonomy");
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(0));

        context.EnforceRetentionPolicy();

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.Empty);
            Assert.That(context.GetNextGeneration().Path, Is.EqualTo($"{indexRoot}/i-g0000001-p_False"));
        });
    }


    [Test]
    public void EnforceRetentionPolicy_UnpublishedIndexWithStrayPublishedTaxonomy_ClearsBoth()
    {
        // The state a failed publish left behind on the sample site.
        CreateFolder("i-g0000001-p_False");
        CreateFolder("i-g0000001-p_True_taxonomy");
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(0));

        context.EnforceRetentionPolicy();

        Assert.That(GenerationFolders(), Is.Empty);
    }


    // ---- Publishing ----

    [Test]
    public void PublishIndex_MovesIndexAndTaxonomy()
    {
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_False_taxonomy", "taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True"), Is.EqualTo("index"));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("taxonomy"));
        });
    }


    [Test]
    public void PublishIndex_PublishedTaxonomyAlreadyExists_ReplacesStaleTaxonomy()
    {
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_False_taxonomy", "new taxonomy");
        CreateFolder("i-g0000001-p_True_taxonomy", "stale taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("new taxonomy"));
        });
    }


    [Test]
    public void PublishIndex_PublishedIndexAndTaxonomyAlreadyExist_ReplacesBoth()
    {
        CreateFolder("i-g0000001-p_False", "new index");
        CreateFolder("i-g0000001-p_False_taxonomy", "new taxonomy");
        CreateFolder("i-g0000001-p_True", "stale index");
        CreateFolder("i-g0000001-p_True_taxonomy", "stale taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single(x => !x.IsPublished));

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True"), Is.EqualTo("new index"));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("new taxonomy"));
        });
    }


    [Test]
    public void PublishIndex_NoUnpublishedTaxonomy_DoesNotKeepStalePublishedTaxonomy()
    {
        // A stale published taxonomy would otherwise be paired with the newly published index.
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_True_taxonomy", "stale taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True" }));
    }


    [Test]
    public void PublishIndex_LastGenerationAlreadyPublished_IsNoOp()
    {
        CreateFolder("i-g0000001-p_True", "index");
        CreateFolder("i-g0000001-p_True_taxonomy", "taxonomy");
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(1));

        // The task processor asks to publish after every batch; once published this points at generation 2,
        // which nobody created.
        var next = context.GetNextOrOpenNextGeneration();

        Assert.DoesNotThrow(() => context.PublishIndex(next));
        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }));
    }


    // ---- The race: a search resolving the published generation while a rebuild publishes it ----

    [Test]
    public void Search_ResolvingPublishedIndexMidPublish_DoesNotCreateStrayTaxonomy_AndFacetsWork()
    {
        // Generation 1 has been built and published with real facets.
        WriteFacetedIndex("i-g0000001-p_True", "i-g0000001-p_True_taxonomy", "Coffee", "Tea", "Grinders");

        // The model a search resolved with the old publish order, between "index renamed" and "taxonomy
        // renamed": the published index paired with the unpublished taxonomy path, which the publish then
        // renamed away. Opening the taxonomy lazily used to recreate that folder with an empty taxonomy.
        var staleModel = new IndexStorageModel(
            $"{indexRoot}/i-g0000001-p_True", $"{indexRoot}/i-g0000001-p_False_taxonomy", 1, true);

        using var analyzer = new StandardAnalyzer(Version);
        var stale = CachedIndex.Open(staleModel, analyzer);
        using (var lease = stale.TryAcquire(withTaxonomy: true))
        {
            Assert.That(lease!.TaxonomyReader, Is.Not.Null);
        }
        stale.Retire();

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }),
            "a reader must never create a generation folder");

        // The next search (after invalidation) resolves the real pair and faceting works.
        var cached = CachedIndex.Open(strategy.GetExistingIndices(indexRoot).Single(), analyzer);
        using (var lease = cached.TryAcquire(withTaxonomy: true))
        {
            var facets = RunFacetSearch(lease!.Searcher, lease.TaxonomyReader!);
            Assert.That(facets.LabelValues.Select(x => x.Label), Is.EquivalentTo(new[] { "Coffee", "Tea", "Grinders" }));
        }
        cached.Retire();
    }


    [Test]
    public void FacetSearch_PublishedIndexPairedWithStrayEmptyTaxonomy_ThrowsIndexOutOfRange()
    {
        // Documents the reported symptom: the stray taxonomy a reader created holds only the root ordinal, so
        // the index's facet ordinals exceed the taxonomy reader's size.
        WriteFacetedIndex("i-g0000001-p_True", "i-g0000001-p_True_taxonomy", "Coffee", "Tea", "Grinders");
        WriteFacetedIndex(null, "i-g0000001-p_False_taxonomy");
        var mismatched = new IndexStorageModel(
            $"{indexRoot}/i-g0000001-p_True", $"{indexRoot}/i-g0000001-p_False_taxonomy", 1, true);

        using var analyzer = new StandardAnalyzer(Version);
        var cached = CachedIndex.Open(mismatched, analyzer);
        using (var lease = cached.TryAcquire(withTaxonomy: true))
        {
            Assert.Throws<IndexOutOfRangeException>(() => RunFacetSearch(lease!.Searcher, lease.TaxonomyReader!));
        }
        cached.Retire();

        // The lookup never produces that pairing.
        Assert.That(strategy.GetExistingIndices(indexRoot).Single().TaxonomyPath, Does.EndWith("i-g0000001-p_True_taxonomy"));
    }


    [Test]
    public void Search_ResolvingPublishedIndexAfterItWasRemoved_DoesNotRecreateFolder()
    {
        var removedModel = new IndexStorageModel(
            $"{indexRoot}/i-g0000001-p_True", $"{indexRoot}/i-g0000001-p_True_taxonomy", 1, true);
        CreateFolder("i-g0000002-p_False");

        using var analyzer = new StandardAnalyzer(Version);
        var cached = CachedIndex.Open(removedModel, analyzer);
        using (var lease = cached.TryAcquire(withTaxonomy: true))
        {
            Assert.That(lease!.Searcher.IndexReader.NumDocs, Is.Zero);
        }
        cached.Retire();

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000002-p_False" }));
    }


    [Test]
    public void Search_DuringPublish_SeesEitherNothingOrTheCompletePublishedPair()
    {
        // Publishing renames the taxonomy first. In the intermediate state no published index exists yet, so
        // a reader serves an empty index instead of a published index without its taxonomy.
        CreateFolder("i-g0000001-p_False");
        CreateFolder("i-g0000001-p_True_taxonomy");
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(0));

        Assert.That(context.TryGetPublishedIndex(), Is.Null);
    }


    [Test]
    public void RebuildCycle_FromObservedBrokenState_RecoversWithFacets()
    {
        // Broken state: published index + its taxonomy + an empty stray unpublished taxonomy.
        WriteFacetedIndex("i-g0000001-p_True", "i-g0000001-p_True_taxonomy", "Coffee", "Tea");
        WriteFacetedIndex(null, "i-g0000001-p_False_taxonomy");
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(0));

        // Reset (retention + next generation), index, publish - what an ordinary rebuild does.
        context.EnforceRetentionPolicy();
        var next = context.GetNextGeneration();
        Assert.That(next.Generation, Is.EqualTo(1));
        WriteFacetedIndex("i-g0000001-p_False", "i-g0000001-p_False_taxonomy", "Coffee", "Tea", "Brewers");
        context.PublishIndex(context.GetNextOrOpenNextGeneration());

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_True", "i-g0000001-p_True_taxonomy" }));

        using var analyzer = new StandardAnalyzer(Version);
        var cached = CachedIndex.Open(context.TryGetPublishedIndex(), analyzer);
        using (var lease = cached.TryAcquire(withTaxonomy: true))
        {
            var facets = RunFacetSearch(lease!.Searcher, lease.TaxonomyReader!);
            Assert.That(facets.LabelValues.Select(x => x.Label), Is.EquivalentTo(new[] { "Coffee", "Tea", "Brewers" }));
        }
        cached.Retire();
    }


    // ---- Helpers ----


    private void CreateFolder(string name, string? marker = null)
    {
        string path = IOPath.Combine(indexRoot, name);
        IODirectory.CreateDirectory(path);
        if (marker is not null)
        {
            File.WriteAllText(IOPath.Combine(path, "marker.txt"), marker);
        }
    }


    private string Marker(string name) => File.ReadAllText(IOPath.Combine(indexRoot, name, "marker.txt"));


    private string[] GenerationFolders() =>
        IODirectory.Exists(indexRoot)
            ? [.. IODirectory.GetDirectories(indexRoot).Select(IOPath.GetFileName).Where(x => x!.StartsWith("i-g")).Select(x => x!)]
            : [];


    /// <summary>
    /// Writes one document per category into a real index and taxonomy on disk. A null index folder writes
    /// only an (empty when no categories) taxonomy.
    /// </summary>
    private void WriteFacetedIndex(string? indexFolder, string taxonomyFolder, params string[] categories)
    {
        var config = new FacetsConfig();
        using var taxonomyDir = FSDirectory.Open(IOPath.Combine(indexRoot, taxonomyFolder));
        using var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDir);

        if (indexFolder is not null)
        {
            using var analyzer = new StandardAnalyzer(Version);
            using var indexDir = FSDirectory.Open(IOPath.Combine(indexRoot, indexFolder));
            using var writer = new IndexWriter(indexDir, new IndexWriterConfig(Version, analyzer));
            foreach (string category in categories)
            {
                Document document =
                [
                    new StringField("Name", category, Field.Store.YES),
                    new FacetField("Category", category)
                ];
                writer.AddDocument(config.Build(taxonomyWriter, document));
            }
            writer.Commit();
        }

        taxonomyWriter.Commit();
    }


    private static FacetResult RunFacetSearch(IndexSearcher searcher, TaxonomyReader taxonomyReader)
    {
        var config = new FacetsConfig();
        var drillSideways = new DrillSideways(searcher, config, taxonomyReader);
        var result = drillSideways.Search(new DrillDownQuery(config, new MatchAllDocsQuery()), null, null, 10, null, false, false);

        return result.Facets.GetTopChildren(10, "Category");
    }
}
