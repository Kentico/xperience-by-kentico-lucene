using Amazon.S3;

using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Helpers.Caching.Abstractions;
using CMS.IO;
using CMS.Tests;
using CMS.Websites;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using Testcontainers.Azurite;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;

using AccountInfo = Kentico.Xperience.AzureStorage.AccountInfo;
using AmazonStorageProvider = Kentico.Xperience.AmazonStorage.AmazonStorageProvider;
using AzureStorageProvider = Kentico.Xperience.AzureStorage.AzureStorageProvider;
using CmsDirectory = CMS.IO.Directory;
using CmsFile = CMS.IO.File;
using IOPath = System.IO.Path;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Runs rebuilds, content events and direct writes through <see cref="DefaultLuceneClient"/> and
/// <see cref="DefaultLuceneTaskProcessor"/> against real index folders: local storage, Kentico's Azure Blob provider
/// backed by Azurite and Kentico's Amazon S3 provider backed by S3Mock (emulators started with Testcontainers; needs
/// Docker). Searches go through <see cref="LuceneIndexSearcherProvider"/>, so they also check that the cached searcher
/// is invalidated.
/// </summary>
/// <remarks>The storage setup follows <see cref="GenerationStorageStrategyStorageTests"/>; see its remarks.</remarks>
[TestFixture(StorageKind.Local)]
[TestFixture(StorageKind.Azure)]
[TestFixture(StorageKind.S3)]
[NonParallelizable]
public class RebuildPipelineTests : UnitTests
{
    private const string IndexName = "PipelineIndex";
    private const string TitleField = "Title";
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.37.0";
    private const string S3MockImage = "adobe/s3mock:5.2.3";
    private const ushort S3MockPort = 9090;
    private const string S3EndpointVariable = "AWS_ENDPOINT_URL_S3";
    private const string S3AccessKeyId = "test";
    private const string S3AccessKey = "test";
    private const string S3Bucket = "lucene-pipeline-tests";

    private readonly StorageKind storageKind;
    private readonly string storageRoot;

    private AzuriteContainer? azurite;
    private IContainer? s3Mock;
    private string? s3Endpoint;
    private string tempRoot = null!;
    private string testRoot = null!;
    private string indexRoot = null!;

    private RecordingEventLog log = null!;
    private TestStrategy strategy = null!;
    private LuceneIndex index = null!;
    private LuceneIndexSearcherProvider searcherProvider = null!;
    private DefaultLuceneClient client = null!;
    private DefaultLuceneTaskProcessor processor = null!;
    private DefaultLuceneIndexService indexService = null!;
    private List<LuceneQueueItem> queue = null!;


    public RebuildPipelineTests(StorageKind storageKind)
    {
        this.storageKind = storageKind;
        storageRoot = $"App_Data/LRP{storageKind}";
    }


    protected override void RegisterTestServices()
    {
        base.RegisterTestServices();
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());

        // Resolved by the web farm tasks a rebuild or an invalidation creates.
        Service.Use<IEventLogService>(Substitute.For<IEventLogService>());
        Service.Use<ILuceneIndexService>(Substitute.For<ILuceneIndexService>());
        Service.Use<ILuceneIndexManager>(Substitute.For<ILuceneIndexManager>());
        Service.Use<LuceneIndexSearcherProvider>(new LuceneIndexSearcherProvider());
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
            s3Mock = new ContainerBuilder(S3MockImage)
                .WithPortBinding(S3MockPort, true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(S3MockPort).ForPath("/")))
                .Build();
            await s3Mock.StartAsync();

            string host = s3Mock.Hostname == "localhost" ? "127.0.0.1" : s3Mock.Hostname;
            s3Endpoint = $"http://{host}:{s3Mock.GetMappedPublicPort(S3MockPort)}";

            var config = new AmazonS3Config { ServiceURL = s3Endpoint, ForcePathStyle = true };
            using var s3Client = new AmazonS3Client(S3AccessKeyId, S3AccessKey, config);
            await s3Client.PutBucketAsync(S3Bucket);

            Environment.SetEnvironmentVariable(S3EndpointVariable, s3Endpoint);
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


    [SetUp]
    public void SetUp()
    {
        if (azurite is not null)
        {
            var account = AccountInfo.CurrentAccount;
            account.AccountName = AzuriteBuilder.AccountName;
            account.SharedKey = AzuriteBuilder.AccountKey;
            account.BlobEndpoint = azurite.GetBlobEndpoint();
            StorageHelper.MapStoragePath($"~/{storageRoot}", AzureStorageProvider.Create());
        }
        else if (s3Mock is not null)
        {
            var appSettings = Service.Resolve<IAppSettingsService>();
            appSettings["CMSAmazonRestApiEndPoint"] = s3Endpoint;
            appSettings["CMSAmazonAccessKeyID"] = S3AccessKeyId;
            appSettings["CMSAmazonAccessKey"] = S3AccessKey;
            appSettings["CMSAmazonBucketName"] = S3Bucket;
            StorageHelper.MapStoragePath($"~/{storageRoot}", AmazonStorageProvider.Create());
        }

        tempRoot = IOPath.Combine(IOPath.GetTempPath(), "lucene-pipeline-tests", Guid.NewGuid().ToString("N"));
        testRoot = $"{storageRoot}/{Guid.NewGuid().ToString("N")[..8]}";
        indexRoot = $"{testRoot}/Idx";

        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(tempRoot);

        log = new RecordingEventLog();
        strategy = new TestStrategy();

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(TestStrategy)).Returns(strategy);

        index = new LuceneIndex(
            new LuceneIndexModel
            {
                IndexName = IndexName,
                LanguageNames = ["en", "cs"],
                StrategyName = nameof(TestStrategy),
                Channels = [],
                ReusableContentTypeNames = [],
            },
            new Dictionary<string, Type> { [nameof(TestStrategy)] = typeof(TestStrategy) },
            [],
            LuceneVersion.LUCENE_48)
        {
            StorageContext = new IndexStorageContext(new GenerationStorageStrategy(log, environment), indexRoot, new IndexRetentionPolicy(0))
        };

        var indexManager = Substitute.For<ILuceneIndexManager>();
        indexManager.GetIndex(IndexName).Returns(index);
        indexManager.GetRequiredIndex(IndexName).Returns(index);
        indexManager.GetAllIndices().Returns([index]);

        var webFarmService = Substitute.For<IWebFarmService>();
        searcherProvider = new LuceneIndexSearcherProvider();
        var invalidator = new LuceneSearchCacheInvalidator(searcherProvider, webFarmService);
        indexService = new DefaultLuceneIndexService(environment);
        queue = [];

        client = new DefaultLuceneClient(
            Substitute.For<ICacheAccessor>(),
            indexService,
            Substitute.For<ILuceneSearchService>(),
            Substitute.For<IContentQueryExecutor>(),
            serviceProvider,
            Substitute.For<IInfoProvider<ContentLanguageInfo>>(),
            Substitute.For<IProgressiveCache>(),
            log,
            indexManager,
            webFarmService,
            invalidator,
            Options.Create(new LuceneSearchOptions()))
        {
            EnqueueItem = queue.Add
        };

        processor = new DefaultLuceneTaskProcessor(client, log, Substitute.For<IWebPageUrlRetriever>(), serviceProvider, indexManager, invalidator);
    }


    [TearDown]
    public void TearDown()
    {
        // Close the cached readers before the folders are deleted.
        searcherProvider.Dispose();

        try
        {
            CmsDirectory.Delete(testRoot, true);
            if (System.IO.Directory.Exists(tempRoot))
            {
                System.IO.Directory.Delete(tempRoot, true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }


    [Test]
    public async Task RebuildTwice_SearchDuringSecondRebuild_ServesFirstRebuildThenSecond()
    {
        await RebuildAndProcess(Item("A"), Item("B"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));

        StartRebuild(Item("C"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }), "search during the rebuild");

        await ProcessQueue();
        Assert.That(Titles(), Is.EqualTo(new[] { "C" }));
    }


    [Test]
    public async Task InterruptedRebuild_ThenItemDeleted_NextRebuildDoesNotKeepIt()
    {
        await RebuildAndProcess(Item("A"), Item("B"));

        // The second rebuild indexes both items, then the application stops before its marker.
        StartRebuild(Item("A"), Item("B"));
        await ProcessQueue(2);
        queue.Clear();

        // B is deleted, and the next rebuild no longer finds it.
        await RebuildAndProcess(Item("A"));

        Assert.That(Titles(), Is.EqualTo(new[] { "A" }));
    }


    [Test]
    public async Task RebuildItemsSplitOverTwoRuns_NothingPublishedBeforeMarker()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        StartRebuild(Item("A"), Item("B"), Item("C"));
        await ProcessQueue(2);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
        });

        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B", "C" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration + 1));
        });
    }


    [Test]
    public async Task ZeroItemRebuild_PublishesEmptyGeneration()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        await RebuildAndProcess();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.Empty);
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration + 1));
        });
    }


    [Test]
    public async Task EveryRebuildItemFails_NothingPublished_OldGenerationServes_ErrorLogged()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        await RebuildAndProcess(Item("fail 1"), Item("fail 2"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
            Assert.That(log.Events.Any(e => e.EventType == EventTypeEnum.Error && e.EventCode == "INDEX_REBUILD_FAILED"), Is.True);
            Assert.That(LuceneRebuildIdFile.IsRebuildInterrupted(index.StorageContext), Is.True, "the unpublished generation is left for the startup warning");
        });
    }


    [Test]
    public async Task SomeRebuildItemsFail_PublishedWithoutThem_CountLogged()
    {
        await RebuildAndProcess(Item("Old"));

        await RebuildAndProcess(Item("A"), Item("fail 1"), Item("B"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));
            Assert.That(log.Events.Any(e => e.EventType == EventTypeEnum.Warning
                && e.EventCode == "INDEX_REBUILD_ITEMS_FAILED"
                && e.EventDescription.Contains("1 of 3")), Is.True);
        });
    }


    [Test]
    public async Task SecondRebuildWhileFirstStillQueued_FirstStopsAndDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));

        var first = StartRebuild(Item("A"), Item("B"));
        StartRebuild(Item("C"));
        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "C" }));
            Assert.That(SupersededLogged(first), Is.True);
        });
    }


    [Test]
    public async Task RebuildIdFileChangedByAnotherInstance_RebuildStopsAndDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        var rebuildId = StartRebuild(Item("A"), Item("B"));
        LuceneRebuildIdFile.Write(indexRoot, Guid.NewGuid());
        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
            Assert.That(SupersededLogged(rebuildId), Is.True);
        });
    }


    [Test]
    public async Task RebuildIdFileChangedBeforePublish_RebuildDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));

        StartRebuild(Item("A"));
        await ProcessQueue(1);
        LuceneRebuildIdFile.Write(indexRoot, Guid.NewGuid());
        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task UnpublishedGenerationPresent_DirectUpsertAndDelete_VisibleAtOnceAndAfterPublish(bool withFacets)
    {
        strategy.UseFacets = withFacets;
        var a = Item("A");
        var b = Item("B");
        await RebuildAndProcess(a, b);
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }), "warms the cached searcher");

        StartRebuild(a, b);
        await ProcessQueue(2);

        await client.UpsertRecords([Document(Item("N"))], IndexName, CancellationToken.None);
        await client.DeleteRecords([b.ItemGuid.ToString()], IndexName);

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "before the rebuild is published");

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "after the rebuild is published");
    }


    [Test]
    public async Task UnpublishedGenerationPresent_ContentEvents_VisibleAtOnceAndAfterPublish()
    {
        var a = Item("A");
        var b = Item("B");
        await RebuildAndProcess(a, b);
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));

        StartRebuild(a, b);
        await ProcessQueue(2);

        await processor.ProcessLuceneTasks(
        [
            new LuceneQueueItem(Item("N"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(b, LuceneTaskType.DELETE, IndexName),
        ], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "before the rebuild is published");

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "after the rebuild is published");
    }


    [Test]
    public async Task UnpublishedGenerationUnreadable_PublishedWriteStillSucceeds()
    {
        await RebuildAndProcess(Item("A"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A" }));

        // A broken unpublished generation, as left by a crash: its commit point is garbage.
        var published = index.StorageContext.TryGetPublishedIndex()!;
        string unpublishedPath = $"{indexRoot}/i-g{published.Generation + 1:0000000}-p_False";
        CmsDirectory.CreateDirectory(unpublishedPath);
        CmsFile.WriteAllText($"{unpublishedPath}/segments_1", "not a Lucene commit");
        CmsFile.WriteAllText($"{unpublishedPath}/segments.gen", "not a Lucene commit");

        await client.UpsertRecords([Document(Item("N"))], IndexName, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }));
            Assert.That(log.Events.Any(e => e.EventCode == "INDEX_WRITE_UNPUBLISHED"), Is.True);
        });
    }


    [Test]
    public async Task StrategyReturnsNullForOneLanguage_OtherLanguagesStay()
    {
        var guid = Guid.NewGuid();
        await RebuildAndProcess(Item("A en", "en", guid), Item("A cs", "cs", guid));

        strategy.NullNames.Add("A en");
        await processor.ProcessLuceneTasks([new LuceneQueueItem(Item("A en", "en", guid), LuceneTaskType.UPDATE, IndexName)], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A cs" }));
    }


    [Test]
    public async Task DeleteEventForOneLanguage_OtherLanguagesStay()
    {
        var guid = Guid.NewGuid();
        await RebuildAndProcess(Item("A en", "en", guid), Item("A cs", "cs", guid));

        await processor.ProcessLuceneTasks([new LuceneQueueItem(Item("A cs", "cs", guid), LuceneTaskType.DELETE, IndexName)], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A en" }));
    }


    [Test]
    public async Task OneItemThrows_RestOfItsBatchIsIndexed()
    {
        await RebuildAndProcess();

        await processor.ProcessLuceneTasks(
        [
            new LuceneQueueItem(Item("A"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(Item("fail 1"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(Item("B"), LuceneTaskType.UPDATE, IndexName),
        ], CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));
            Assert.That(log.Events.Count(e => e.EventCode == "INDEX_ITEM_FAILED"), Is.EqualTo(1));
        });
    }


    [Test]
    public async Task ResetWithReaderOpenOnPublishedGeneration_DoesNotFail()
    {
        await RebuildAndProcess(Item("A"));

        using (var lease = searcherProvider.Acquire(index))
        {
            Assert.DoesNotThrow(() => indexService.ResetIndex(index));
            Assert.That(lease.Searcher.IndexReader.NumDocs, Is.EqualTo(1));
        }

        Assert.That(index.StorageContext.TryGetPublishedIndex(), Is.Not.Null);
    }


    [Test]
    public async Task SeveralRebuilds_KeepTwoGenerations()
    {
        for (int i = 0; i < 4; i++)
        {
            StartRebuild(Item($"R{i}"));
            Assert.That(IndexFolders(), Has.Length.LessThanOrEqualTo(2), $"during rebuild {i}");

            await ProcessQueue();
            Assert.That(IndexFolders(), Has.Length.LessThanOrEqualTo(2), $"after rebuild {i}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(IndexFolders(), Has.Length.EqualTo(2));
            Assert.That(Titles(), Is.EqualTo(new[] { "R3" }));
        });
    }


    [Test]
    public async Task RebuildIdFile_IsNotAGenerationAndSurvivesCleanup()
    {
        var rebuildId = StartRebuild(Item("A"));
        await ProcessQueue();
        await RebuildAndProcess(Item("B"));

        Assert.Multiple(() =>
        {
            Assert.That(LuceneRebuildIdFile.Read(indexRoot), Is.Not.Null.And.Not.EqualTo(rebuildId));
            Assert.That(IndexFolders(), Has.Length.EqualTo(2));
            Assert.That(LuceneRebuildIdFile.IsRebuildInterrupted(index.StorageContext), Is.False);
        });
    }


    private Guid StartRebuild(params IIndexEventItemModel[] items)
    {
        var rebuildId = client.BeginRebuild(index);
        client.QueueRebuild(index, rebuildId, items);
        return rebuildId;
    }


    private async Task RebuildAndProcess(params IIndexEventItemModel[] items)
    {
        StartRebuild(items);
        await ProcessQueue();
    }


    /// <summary>
    /// Processes queued items in one worker run, like <c>LuceneQueueWorker</c>: all of them, or the first
    /// <paramref name="count"/>.
    /// </summary>
    private async Task ProcessQueue(int? count = null)
    {
        var items = queue.Take(count ?? queue.Count).ToList();
        queue.RemoveRange(0, items.Count);

        await processor.ProcessLuceneTasks(items, CancellationToken.None);
    }


    private string[] Titles()
    {
        using var lease = searcherProvider.Acquire(index);
        var searcher = lease.Searcher;
        var hits = searcher.Search(new MatchAllDocsQuery(), 1000).ScoreDocs;

        return [.. hits.Select(hit => searcher.Doc(hit.Doc).Get(TitleField)).Order(StringComparer.Ordinal)];
    }


    private bool SupersededLogged(Guid rebuildId) =>
        log.Events.Any(e => e.EventCode == "INDEX_REBUILD_SUPERSEDED" && e.EventDescription.Contains(rebuildId.ToString()));


    private string[] IndexFolders() =>
        [.. CmsDirectory.GetDirectories(indexRoot)
            .Select(GenerationStorageStrategy.GetFolderName)
            .Where(x => x.StartsWith("i-g", StringComparison.OrdinalIgnoreCase) && !x.EndsWith("_taxonomy", StringComparison.OrdinalIgnoreCase))];


    private static IndexEventReusableItemModel Item(string name, string language = "en", Guid? guid = null) =>
        new(1, guid ?? Guid.NewGuid(), language, "Test.Item", name, false, 1, 1);


    private Document Document(IIndexEventItemModel item)
    {
        var document = strategy.Map(item)!;
        document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, item.ItemGuid.ToString(), Field.Store.YES));
        document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, item.LanguageName, Field.Store.YES));
        return document;
    }


    /// <summary>
    /// Maps an item to a document with its name as the title. Throws for names starting with "fail" and returns
    /// <see langword="null"/> for names in <see cref="NullNames"/>.
    /// </summary>
    private sealed class TestStrategy : ILuceneIndexingStrategy
    {
        public bool UseFacets { get; set; }

        public HashSet<string> NullNames { get; } = [];


        public Document? Map(IIndexEventItemModel item)
        {
            if (item.Name.StartsWith("fail", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Strategy failure for {item.Name}");
            }

            if (NullNames.Contains(item.Name))
            {
                return null;
            }

            Document document = [new StringField(TitleField, item.Name, Field.Store.YES)];
            if (UseFacets)
            {
                document.Add(new FacetField("Category", item.Name));
            }

            return document;
        }


        public Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken) =>
            Task.FromResult(Map(item));


        public FacetsConfig? FacetsConfigFactory() => UseFacets ? new FacetsConfig() : null;


        public Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) =>
            Task.FromResult(Enumerable.Empty<IIndexEventItemModel>());


        public Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) =>
            Task.FromResult(Enumerable.Empty<IIndexEventItemModel>());
    }
}


/// <summary>
/// Records the events logged through <see cref="IEventLogService"/>.
/// </summary>
internal sealed class RecordingEventLog : IEventLogService
{
    private readonly List<EventLogData> events = [];

    public IReadOnlyList<EventLogData> Events
    {
        get
        {
            lock (events)
            {
                return [.. events];
            }
        }
    }

    public void LogEvent(EventLogData eventLogData)
    {
        lock (events)
        {
            events.Add(eventLogData);
        }
    }
}
