using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Helpers.Caching.Abstractions;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Scaling;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Search;
using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

using CmsDirectory = CMS.IO.Directory;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// One application instance of the Lucene integration over real index folders: its own client, task processor,
/// searcher cache, event log and web farm service. Several instances in one test act as the servers of a web farm.
/// </summary>
/// <remarks>
/// Web farm tasks an instance creates are collected in <see cref="SentTasks"/>; <see cref="DeliverTo"/> runs them on
/// another instance, the way the web farm runs a task on every server except its creator.
/// </remarks>
internal sealed class LuceneTestInstance : IDisposable
{
    internal const string IndexName = "PipelineIndex";
    internal const string TitleField = "Title";

    private readonly string contentRoot;


    public LuceneTestInstance(string name, string indexRoot)
    {
        Name = name;
        IndexRoot = indexRoot;
        contentRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lucene-instance-tests", Guid.NewGuid().ToString("N"));

        // Each server has its own content root, so its own process-local write locks.
        var environment = Substitute.For<IHostEnvironment>();
        environment.ContentRootPath.Returns(contentRoot);

        Log = new RecordingEventLog();
        Strategy = new TestStrategy();
        Storage = new FaultInjectingStorageStrategy(new GenerationStorageStrategy(Log, environment));

        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(TestStrategy)).Returns(Strategy);

        Index = new LuceneIndex(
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
            StorageContext = new IndexStorageContext(Storage, indexRoot, new IndexRetentionPolicy(0))
        };

        IndexManager = Substitute.For<ILuceneIndexManager>();
        IndexManager.GetIndex(IndexName).Returns(Index);
        IndexManager.GetRequiredIndex(IndexName).Returns(Index);
        IndexManager.GetAllIndices().Returns([Index]);

        WebFarmService = Substitute.For<IWebFarmService>();
        WebFarmService.ServerName.Returns(name);
        WebFarmService.When(x => x.CreateTask(Arg.Any<WebFarmTaskBase>()))
            .Do(call => SentTasks.Add(call.Arg<WebFarmTaskBase>()));

        SearcherProvider = new LuceneIndexSearcherProvider();
        var cacheInvalidator = new LuceneSearchCacheInvalidator(SearcherProvider, WebFarmService);
        IndexService = new DefaultLuceneIndexService(environment);

        Client = new DefaultLuceneClient(
            Substitute.For<ICacheAccessor>(),
            IndexService,
            Substitute.For<ILuceneSearchService>(),
            services,
            Log,
            IndexManager,
            WebFarmService,
            cacheInvalidator,
            new LuceneIndexedItemEnumerator(
                Substitute.For<IContentQueryExecutor>(),
                Substitute.For<IInfoProvider<ContentLanguageInfo>>(),
                Substitute.For<IProgressiveCache>(),
                Options.Create(new LuceneSearchOptions())),
            new LuceneRebuildTracker())
        {
            EnqueueItem = Queue.Add
        };

        serviceProvider = services;
        invalidator = cacheInvalidator;
        DefaultProcessor = CreateProcessor(Client);
        Processor = DefaultProcessor;
    }


    private readonly IServiceProvider serviceProvider;
    private readonly LuceneSearchCacheInvalidator invalidator;


    /// <summary>
    /// Creates a task processor of this instance that writes through <paramref name="client"/>.
    /// </summary>
    public DefaultLuceneTaskProcessor CreateProcessor(ILuceneClient client) =>
        new(client, Log, Substitute.For<IWebPageUrlRetriever>(), serviceProvider, IndexManager, invalidator);


    public string Name { get; }
    public string IndexRoot { get; }
    public RecordingEventLog Log { get; }
    public TestStrategy Strategy { get; }
    public FaultInjectingStorageStrategy Storage { get; }
    public LuceneIndex Index { get; }
    public ILuceneIndexManager IndexManager { get; }
    public IWebFarmService WebFarmService { get; }
    public LuceneIndexSearcherProvider SearcherProvider { get; }
    public DefaultLuceneIndexService IndexService { get; }
    public DefaultLuceneClient Client { get; }
    public DefaultLuceneTaskProcessor Processor { get; set; }

    /// <summary>The default task processor of this instance, as registered next to a custom one.</summary>
    public DefaultLuceneTaskProcessor DefaultProcessor { get; }

    /// <summary>The in-memory indexing queue of this instance.</summary>
    public List<LuceneQueueItem> Queue { get; } = [];

    /// <summary>Web farm tasks this instance created that were not delivered yet.</summary>
    public List<WebFarmTaskBase> SentTasks { get; } = [];


    public Guid StartRebuild(params IIndexEventItemModel[] items)
    {
        var rebuildId = Client.BeginRebuild(Index);
        Client.QueueRebuild(Index, rebuildId, items);
        return rebuildId;
    }


    public async Task RebuildAndProcess(params IIndexEventItemModel[] items)
    {
        StartRebuild(items);
        await ProcessQueue();
    }


    /// <summary>
    /// Runs the queue worker once over all queued items, or the first <paramref name="count"/>: replays them to the
    /// other servers where the storage needs it, then processes them here.
    /// </summary>
    public Task ProcessQueue(int? count = null) => ProcessQueueWith(Processor, count);


    /// <summary>
    /// Runs the queue worker once, as <see cref="ProcessQueue"/>, with <paramref name="processor"/> registered as the
    /// task processor.
    /// </summary>
    public async Task ProcessQueueWith(ILuceneTaskProcessor processor, int? count = null)
    {
        var items = Queue.Take(count ?? Queue.Count).ToList();
        Queue.RemoveRange(0, items.Count);

        await LuceneQueueWorker.ReplayAndProcess(items, processor, WebFarmService, _ => LuceneQueueWorker.IsSharedStoragePath(IndexRoot), () => DefaultProcessor);
    }


    /// <summary>
    /// Runs the web farm tasks this instance created on <paramref name="target"/>, in order, and forgets them.
    /// </summary>
    public void DeliverTo(LuceneTestInstance target)
    {
        var tasks = SentTasks.ToList();
        SentTasks.Clear();

        foreach (var task in tasks)
        {
            target.Execute(task);
        }
    }


    /// <summary>
    /// Runs a web farm task created elsewhere with this instance's services, copying the task's data the way the web
    /// farm transfers it.
    /// </summary>
    public void Execute(WebFarmTaskBase task)
    {
        switch (task)
        {
            case ResetIndexWebFarmTask reset:
                new ResetIndexWebFarmTask(Log, IndexService, IndexManager, SearcherProvider)
                {
                    IndexName = reset.IndexName,
                    CreatorName = reset.CreatorName,
                    RebuildId = reset.RebuildId,
                }.ExecuteTask();
                break;
            case ProcessLuceneTasksWebFarmTask process:
                new ProcessLuceneTasksWebFarmTask(Log, Processor, () => DefaultProcessor)
                {
                    CreatorName = process.CreatorName,
                    LuceneWebPageQueueItems = process.LuceneWebPageQueueItems,
                    LuceneReusableQueueItems = process.LuceneReusableQueueItems,
                    LuceneRebuildEndItems = process.LuceneRebuildEndItems,
                }.ExecuteTask();
                break;
            case InvalidateSearchIndexWebFarmTask invalidate:
                new InvalidateSearchIndexWebFarmTask(Log, SearcherProvider)
                {
                    IndexName = invalidate.IndexName,
                    CreatorName = invalidate.CreatorName,
                }.ExecuteTask();
                break;
            default:
                throw new NotSupportedException($"Unexpected web farm task {task.GetType().Name}.");
        }
    }


    /// <summary>
    /// Searches the index through the cached searcher and returns the sorted titles.
    /// </summary>
    public string[] Titles()
    {
        using var lease = SearcherProvider.Acquire(Index);
        var searcher = lease.Searcher;
        var hits = searcher.Search(new MatchAllDocsQuery(), 1000).ScoreDocs;

        return [.. hits.Select(hit => searcher.Doc(hit.Doc).Get(TitleField)).Order(StringComparer.Ordinal)];
    }


    public int? PublishedGeneration => Index.StorageContext.TryGetPublishedIndex()?.Generation;


    public bool Logged(string eventCode, string? descriptionPart = null) =>
        Log.Events.Any(e => e.EventCode == eventCode && (descriptionPart is null || e.EventDescription.Contains(descriptionPart)));


    /// <summary>The index generation folders, without taxonomy folders.</summary>
    public string[] IndexFolders() =>
        CmsDirectory.Exists(IndexRoot)
            ? [.. CmsDirectory.GetDirectories(IndexRoot)
                .Select(GenerationStorageStrategy.GetFolderName)
                .Where(x => x.StartsWith("i-g", StringComparison.OrdinalIgnoreCase) && !x.EndsWith("_taxonomy", StringComparison.OrdinalIgnoreCase))]
            : [];


    public Document Document(IIndexEventItemModel item)
    {
        var document = Strategy.Map(item)!;
        document.Add(new StringField(BaseDocumentProperties.ITEM_GUID, item.ItemGuid.ToString(), Field.Store.YES));
        document.Add(new StringField(BaseDocumentProperties.LANGUAGE_NAME, item.LanguageName, Field.Store.YES));
        return document;
    }


    public static IndexEventReusableItemModel Item(string name, string language = "en", Guid? guid = null) =>
        new(1, guid ?? Guid.NewGuid(), language, "Test.Item", name, false, 1, 1);


    public static LuceneQueueItem Update(IIndexEventItemModel item) => new(item, LuceneTaskType.UPDATE, IndexName);


    public static LuceneQueueItem Delete(IIndexEventItemModel item) => new(item, LuceneTaskType.DELETE, IndexName);


    public void Dispose()
    {
        // Close the cached readers before the folders are deleted.
        SearcherProvider.Dispose();

        try
        {
            if (Directory.Exists(contentRoot))
            {
                Directory.Delete(contentRoot, true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }
}


/// <summary>
/// Maps an item to a document with its name as the title. Throws for names starting with "fail" and returns
/// <see langword="null"/> for names in <see cref="NullNames"/>.
/// </summary>
internal sealed class TestStrategy : ILuceneIndexingStrategy
{
    public bool UseFacets { get; set; }

    public HashSet<string> NullNames { get; } = [];

    /// <summary>
    /// Runs before each item is mapped by the task processor, for example to start a rebuild or cancel processing
    /// while a batch is being mapped.
    /// </summary>
    public Action<IIndexEventItemModel>? OnMap { get; set; }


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

        Document document = [new StringField(LuceneTestInstance.TitleField, item.Name, Field.Store.YES)];
        if (UseFacets)
        {
            document.Add(new FacetField("Category", item.Name));
        }

        return document;
    }


    public Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        OnMap?.Invoke(item);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(Map(item));
    }


    public FacetsConfig? FacetsConfigFactory() => UseFacets ? new FacetsConfig() : null;


    public Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Enumerable.Empty<IIndexEventItemModel>());


    public Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) =>
        Task.FromResult(Enumerable.Empty<IIndexEventItemModel>());
}


/// <summary>
/// Passes every call to the real storage strategy, and can make publishing or writes fail.
/// </summary>
internal sealed class FaultInjectingStorageStrategy(ILuceneIndexStorageStrategy inner) : ILuceneIndexStorageStrategy
{
    public bool FailPublish { get; set; }

    /// <summary>
    /// Generations that can't be written: their paths are moved below the rebuild id file, a file, so opening a
    /// writer fails. For local storage, after a rebuild started.
    /// </summary>
    public Func<IndexStorageModel, bool>? BreakWrites { get; set; }

    public IEnumerable<IndexStorageModel> GetExistingIndices(string indexStoragePath) =>
        inner.GetExistingIndices(indexStoragePath).Select(model => BreakWrites?.Invoke(model) == true
            ? model with
            {
                Path = $"{indexStoragePath}/{LuceneRebuildIdFile.FILE_NAME}/broken",
                TaxonomyPath = $"{indexStoragePath}/{LuceneRebuildIdFile.FILE_NAME}/broken_taxonomy",
            }
            : model);

    public string FormatPath(string indexRoot, int generation, bool isPublished) => inner.FormatPath(indexRoot, generation, isPublished);

    public string FormatTaxonomyPath(string indexRoot, int generation, bool isPublished) => inner.FormatTaxonomyPath(indexRoot, generation, isPublished);

    public void PublishIndex(IndexStorageModel storage)
    {
        if (FailPublish)
        {
            throw new IOException($"Simulated publish failure for '{storage.Path}'.");
        }

        inner.PublishIndex(storage);
    }

    public bool ScheduleRemoval(IndexStorageModel storage) => inner.ScheduleRemoval(storage);

    public bool PerformCleanup(string indexStoragePath) => inner.PerformCleanup(indexStoragePath);

    public Task<bool> DeleteIndex(string indexStoragePath) => inner.DeleteIndex(indexStoragePath);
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


/// <summary>
/// A client that passes every call to another client, as a decorator registered in place of the default client does.
/// </summary>
internal sealed class ForwardingClient(ILuceneClient inner) : ILuceneClient
{
    public Task<int> DeleteRecords(IEnumerable<string> itemGuids, string indexName) => inner.DeleteRecords(itemGuids, indexName);

    public Task<bool> DeleteIndex(LuceneIndex luceneIndex) => inner.DeleteIndex(luceneIndex);

    public Task<ICollection<LuceneIndexStatisticsModel>> GetStatistics(CancellationToken cancellationToken) => inner.GetStatistics(cancellationToken);

    public Task<int> UpsertRecords(IEnumerable<Document> documents, string indexName, CancellationToken cancellationToken) =>
        inner.UpsertRecords(documents, indexName, cancellationToken);

    public Task Rebuild(string indexName, CancellationToken? cancellationToken) => inner.Rebuild(indexName, cancellationToken);
}


/// <summary>
/// A task processor that records the items it receives and passes them on to another processor, as a decorator
/// registered in place of the default processor does.
/// </summary>
internal sealed class RecordingProcessor(ILuceneTaskProcessor inner) : ILuceneTaskProcessor
{
    public List<LuceneQueueItem> Received { get; } = [];

    public Task<int> ProcessLuceneTasks(IEnumerable<LuceneQueueItem> queueItems, CancellationToken cancellationToken, int maximumBatchSize = 100)
    {
        var items = queueItems.ToList();
        Received.AddRange(items);
        return inner.ProcessLuceneTasks(items, cancellationToken, maximumBatchSize);
    }
}


/// <summary>
/// A task processor that handles the items itself and passes none on to the default processor.
/// </summary>
internal sealed class StandaloneProcessor : ILuceneTaskProcessor
{
    public Task<int> ProcessLuceneTasks(IEnumerable<LuceneQueueItem> queueItems, CancellationToken cancellationToken, int maximumBatchSize = 100) =>
        Task.FromResult(0);
}


/// <summary>
/// A task processor that passes only the first item on to <paramref name="inner"/>.
/// </summary>
internal sealed class FirstItemProcessor(ILuceneTaskProcessor inner) : ILuceneTaskProcessor
{
    public Task<int> ProcessLuceneTasks(IEnumerable<LuceneQueueItem> queueItems, CancellationToken cancellationToken, int maximumBatchSize = 100) =>
        inner.ProcessLuceneTasks(queueItems.Take(1), cancellationToken, maximumBatchSize);
}
