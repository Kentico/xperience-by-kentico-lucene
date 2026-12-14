using Amazon.S3;

using CMS.Core;
using CMS.IO;
using CMS.Tests;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;
using Kentico.Xperience.Lucene.Core.Store;

using Lucene.Net.Analysis.Standard;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Facet.Taxonomy;
using Lucene.Net.Facet.Taxonomy.Directory;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;

using Testcontainers.Azurite;

using AccountInfo = Kentico.Xperience.AzureStorage.AccountInfo;
using AmazonStorageProvider = Kentico.Xperience.AmazonStorage.AmazonStorageProvider;
using AzureStorageProvider = Kentico.Xperience.AzureStorage.AzureStorageProvider;
using CmsDirectory = CMS.IO.Directory;
using CmsFile = CMS.IO.File;
using IOPath = System.IO.Path;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Runs <see cref="GenerationStorageStrategy"/> through <c>CMS.IO</c> against local storage, Kentico's Azure Blob
/// storage provider backed by Azurite, and Kentico's Amazon S3 provider backed by Adobe S3Mock (emulators started
/// with Testcontainers; needs Docker).
/// </summary>
/// <remarks>
/// Kentico's Azure provider matches folders by name prefix in <c>Directory.Exists</c>, <c>Move</c> and
/// <c>CreateDirectory</c>, so <c>i-g0000001-p_True</c> "exists" when only <c>i-g0000001-p_True_taxonomy</c> does.
/// These cases failed on Azure before the strategy switched to exact-name checks and its own folder move.
/// Folder names are compared in lowercase: Azure and S3 providers lowercase paths.
/// <para>
/// The S3 provider sends only its first request (the bucket region lookup) to <c>CMSAmazonRestApiEndPoint</c>; it
/// then sets the client's region, which clears the AWS SDK's service URL. The SDK falls back to the
/// <c>AWS_ENDPOINT_URL_S3</c> environment variable, which keeps later requests on the emulator.
/// </para>
/// <para>
/// Uses <see cref="UnitTests"/>, not the lighter <see cref="IsolatedContainerUnitTests"/>: <c>CMS.IO</c> and the Azure
/// provider resolve services that only the application initialization registers (<c>IAppSettingsService</c> and the
/// provider's internal blob client provider). With the isolated container every case fails on service resolution.
/// No database is needed.
/// </para>
/// </remarks>
[TestFixture(StorageKind.Local)]
[TestFixture(StorageKind.Azure)]
[TestFixture(StorageKind.S3)]
[NonParallelizable]
public class GenerationStorageStrategyStorageTests : UnitTests
{
    public enum StorageKind
    {
        Local,
        Azure,
        S3,
    }


    private const LuceneVersion Version = LuceneVersion.LUCENE_48;
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.37.0";
    private const string S3MockImage = "adobe/s3mock:5.2.3";
    private const ushort S3MockPort = 9090;
    private const string S3EndpointVariable = "AWS_ENDPOINT_URL_S3";
    // S3Mock accepts any credentials
    private const string S3AccessKeyId = "test";
    private const string S3AccessKey = "test";
    private const string S3Bucket = "lucene-tests";

    private readonly StorageKind storageKind;
    private readonly string storageRoot;

    private AzuriteContainer? azurite;
    private IContainer? s3Mock;
    private string? s3Endpoint;
    private string tempRoot = null!;
    private string testRoot = null!;
    private string indexRoot = null!;
    private GenerationStorageStrategy strategy = null!;


    public GenerationStorageStrategyStorageTests(StorageKind storageKind)
    {
        this.storageKind = storageKind;
        // Short: Kentico's Azure provider rejects folder paths over 247 characters, and the trash adds a GUID.
        storageRoot = $"App_Data/LST{storageKind}";
    }


    [OneTimeSetUp]
    public async Task StartStorage()
    {
        if (storageKind == StorageKind.Azure)
        {
            azurite = new AzuriteBuilder(AzuriteImage)
                .WithCommand("--skipApiVersionCheck", "--loose")
                .Build();
            await azurite.StartAsync();
        }
        else if (storageKind == StorageKind.S3)
        {
            await StartS3Mock();
        }
    }


    [OneTimeTearDown]
    public async Task StopStorage()
    {
        if (azurite is not null)
        {
            await azurite.DisposeAsync();
        }

        if (s3Mock is not null)
        {
            Environment.SetEnvironmentVariable(S3EndpointVariable, null);
            await s3Mock.DisposeAsync();
        }
    }


    private async Task StartS3Mock()
    {
        s3Mock = new ContainerBuilder(S3MockImage)
            .WithPortBinding(S3MockPort, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(S3MockPort).ForPath("/")))
            .Build();
        await s3Mock.StartAsync();

        // An IP host: the AWS SDK addresses buckets by path for IP endpoints, by subdomain for host names.
        string host = s3Mock.Hostname == "localhost" ? "127.0.0.1" : s3Mock.Hostname;
        s3Endpoint = $"http://{host}:{s3Mock.GetMappedPublicPort(S3MockPort)}";

        var config = new AmazonS3Config { ServiceURL = s3Endpoint, ForcePathStyle = true };
        using var client = new AmazonS3Client(S3AccessKeyId, S3AccessKey, config);
        await client.PutBucketAsync(S3Bucket);

        // Before the provider creates its client: see the remarks
        Environment.SetEnvironmentVariable(S3EndpointVariable, s3Endpoint);
    }


    [SetUp]
    public void SetUp()
    {
        if (azurite is not null)
        {
            // The account normally comes from the CMSAzure* app settings. UnitTests resets static state between
            // tests, so set it for each test, before the provider creates its shared-key client.
            var account = AccountInfo.CurrentAccount;
            account.AccountName = AzuriteBuilder.AccountName;
            account.SharedKey = AzuriteBuilder.AccountKey;
            account.BlobEndpoint = azurite.GetBlobEndpoint();
            StorageHelper.MapStoragePath($"~/{storageRoot}", AzureStorageProvider.Create());
        }
        else if (s3Mock is not null)
        {
            // UnitTests resets static state between tests, so set these for each test, before the provider
            // creates its client
            var appSettings = Service.Resolve<IAppSettingsService>();
            appSettings["CMSAmazonRestApiEndPoint"] = s3Endpoint;
            appSettings["CMSAmazonAccessKeyID"] = S3AccessKeyId;
            appSettings["CMSAmazonAccessKey"] = S3AccessKey;
            appSettings["CMSAmazonBucketName"] = S3Bucket;
            StorageHelper.MapStoragePath($"~/{storageRoot}", AmazonStorageProvider.Create());
        }

        tempRoot = IOPath.Combine(IOPath.GetTempPath(), "lucene-storage-tests", Guid.NewGuid().ToString("N"));
        testRoot = $"{storageRoot}/{Guid.NewGuid().ToString("N")[..8]}";
        indexRoot = $"{testRoot}/Idx";
        CmsDirectory.CreateDirectory(indexRoot);

        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(tempRoot);

        strategy = new GenerationStorageStrategy(Substitute.For<IEventLogService>(), environment);
        AnalyzerStorage.SetAnalyzerLuceneVersion(Version);
    }


    [TearDown]
    public void TearDown()
    {
        try
        {
            CmsDirectory.Delete(testRoot, true);
            System.IO.Directory.Delete(tempRoot, true);
        }
        catch (IOException)
        {
            // best effort
        }
    }


    [Test]
    public void StorageIsMappedAsExpected() =>
        Assert.That(StorageHelper.IsExternalStorage(indexRoot), Is.EqualTo(storageKind != StorageKind.Local));


    [Test]
    public void FolderExists_OnlySiblingSharingPrefix_IsFalse()
    {
        CreateFolder("i-g0000001-p_True_taxonomy", "taxonomy");

        Assert.Multiple(() =>
        {
            Assert.That(GenerationStorageStrategy.FolderExists($"{indexRoot}/i-g0000001-p_True"), Is.False);
            Assert.That(GenerationStorageStrategy.FolderExists($"{indexRoot}/i-g0000001-p_True_taxonomy"), Is.True);
            Assert.That(GenerationStorageStrategy.FolderExists($"{indexRoot}/i-g0000001-p_True_taxonomy/"), Is.True);
            Assert.That(GenerationStorageStrategy.FolderExists($"{testRoot}/Missing/i-g0000001-p_True"), Is.False);
        });
    }


    [Test]
    public void PublishIndex_WithTaxonomy_PublishesBoth()
    {
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_False_taxonomy", "taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_true", "i-g0000001-p_true_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True"), Is.EqualTo("index"));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("taxonomy"));
        });
    }


    [Test]
    public void PublishIndex_SameGenerationPublishedTwice_ReplacesPublishedCopy()
    {
        CreateFolder("i-g0000001-p_False", "first index");
        CreateFolder("i-g0000001-p_False_taxonomy", "first taxonomy");
        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        CreateFolder("i-g0000001-p_False", "second index");
        CreateFolder("i-g0000001-p_False_taxonomy", "second taxonomy");
        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single(x => !x.IsPublished));

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_true", "i-g0000001-p_true_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True"), Is.EqualTo("second index"));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("second taxonomy"));
        });
    }


    [Test]
    public void PublishIndex_StalePublishedTaxonomyWithoutIndex_ReplacesIt()
    {
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_False_taxonomy", "new taxonomy");
        CreateFolder("i-g0000001-p_True_taxonomy", "stale taxonomy");

        strategy.PublishIndex(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_true", "i-g0000001-p_true_taxonomy" }));
            Assert.That(Marker("i-g0000001-p_True"), Is.EqualTo("index"));
            Assert.That(Marker("i-g0000001-p_True_taxonomy"), Is.EqualTo("new taxonomy"));
        });
    }


    [Test]
    public void ScheduleRemoval_StrayPublishedTaxonomy_IsRemoved()
    {
        // A published taxonomy with no published index. On Azure the prefix match used to treat
        // "i-g0000001-p_True" as existing, so this stray was never removed and blocked later publishes.
        CreateFolder("i-g0000001-p_False", "index");
        CreateFolder("i-g0000001-p_True_taxonomy", "stray taxonomy");

        bool removed = strategy.ScheduleRemoval(strategy.GetExistingIndices(indexRoot).Single());

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.True);
            Assert.That(GenerationFolders(), Is.Empty);
        });
    }


    [Test]
    public void RebuildCycle_FacetedIndexInStorage_PublishesAndSearchesWithFacets()
    {
        var context = new IndexStorageContext(strategy, indexRoot, new IndexRetentionPolicy(0));

        for (int rebuild = 0; rebuild < 2; rebuild++)
        {
            // What a rebuild does: reset (retention + next generation), index, publish.
            context.EnforceRetentionPolicy();
            var next = context.GetNextGeneration();
            WriteFacetedIndex(next.Path, strategy.FormatTaxonomyPath(indexRoot, next.Generation, false), "Coffee", "Tea", $"Brewers {rebuild}");
            context.PublishIndex(context.GetNextOrOpenNextGeneration());
        }

        Assert.That(GenerationFolders(), Is.EquivalentTo(new[] { "i-g0000001-p_true", "i-g0000001-p_true_taxonomy" }));

        using var analyzer = new StandardAnalyzer(Version);
        var cached = CachedIndex.Open(context.TryGetPublishedIndex(), analyzer);
        using (var lease = cached.TryAcquire(withTaxonomy: true))
        {
            Assert.That(lease!.Searcher.IndexReader.NumDocs, Is.EqualTo(3));
            var facets = RunFacetSearch(lease.Searcher, lease.TaxonomyReader!);
            Assert.That(facets.LabelValues.Select(x => x.Label), Is.EquivalentTo(new[] { "Coffee", "Tea", "Brewers 1" }));
        }
        cached.Retire();
    }


    private void CreateFolder(string name, string marker)
    {
        string path = $"{indexRoot}/{name}";
        CmsDirectory.CreateDirectory(path);
        CmsFile.WriteAllText($"{path}/marker.txt", marker);
    }


    private string Marker(string name) => CmsFile.ReadAllText($"{indexRoot}/{name}/marker.txt");


    private string[] GenerationFolders() =>
        [.. CmsDirectory.GetDirectories(indexRoot)
            .Select(GenerationStorageStrategy.GetFolderName)
            .Where(x => x.StartsWith("i-g", StringComparison.OrdinalIgnoreCase))
            .Select(x => x.ToLowerInvariant())];


    private static void WriteFacetedIndex(string indexPath, string taxonomyPath, params string[] categories)
    {
        var config = new FacetsConfig();
        using var analyzer = new StandardAnalyzer(Version);
        using var taxonomyDir = CmsIODirectory.Open(taxonomyPath);
        using var indexDir = CmsIODirectory.Open(indexPath);
        using var taxonomyWriter = new DirectoryTaxonomyWriter(taxonomyDir);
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
