using CMS.Base;
using CMS.Core;
using CMS.IO;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Scaling;

namespace Kentico.Xperience.Lucene.Core;

/// <summary>
/// Thread worker which enqueues recently updated or deleted nodes indexed
/// by Lucene and processes the tasks in the background thread.
/// </summary>
internal class LuceneQueueWorker : ThreadQueueWorker<LuceneQueueItem, LuceneQueueWorker>
{
    private readonly ILuceneTaskProcessor luceneTaskProcessor;
    private readonly IWebFarmService webFarmService;
    private readonly ILuceneIndexManager luceneIndexManager;

    /// <inheritdoc />
    protected override int DefaultInterval => 10000;


    /// <summary>
    /// Initializes a new instance of the <see cref="LuceneQueueWorker"/> class.
    /// Should not be called directly- the worker should be initialized during startup using
    /// <see cref="ThreadWorker{T}.EnsureRunningThread"/>.
    /// </summary>
    public LuceneQueueWorker()
    {
        luceneTaskProcessor = Service.Resolve<ILuceneTaskProcessor>() ?? throw new InvalidOperationException($"{nameof(ILuceneTaskProcessor)} is not registered.");
        webFarmService = Service.Resolve<IWebFarmService>();
        luceneIndexManager = Service.Resolve<ILuceneIndexManager>() ?? throw new InvalidOperationException($"{nameof(ILuceneIndexManager)} is not registered.");
    }


    /// <summary>
    /// Adds an <see cref="LuceneQueueItem"/> to the worker queue to be processed.
    /// </summary>
    /// <param name="queueItem">The item to be added to the queue.</param>
    /// <exception cref="InvalidOperationException" />
    public static void EnqueueLuceneQueueItem(LuceneQueueItem queueItem)
    {
        if (queueItem == null || (queueItem.ItemToIndex == null && queueItem.TaskType != LuceneTaskType.PUBLISH_INDEX) || string.IsNullOrEmpty(queueItem.IndexName))
        {
            return;
        }

        if (queueItem.TaskType == LuceneTaskType.UNKNOWN)
        {
            return;
        }

        var indexManager = Service.Resolve<ILuceneIndexManager>() ?? throw new InvalidOperationException($"{nameof(ILuceneIndexManager)} is not registered.");

        if (indexManager.GetIndex(queueItem.IndexName) == null)
        {
            throw new InvalidOperationException($"Attempted to log task for Lucene index '{queueItem.IndexName}' but it is not registered.");
        }

        Current.Enqueue(queueItem, false);
    }


    /// <inheritdoc />
    protected override void Finish() => RunProcess();


    /// <inheritdoc/>
    protected override void ProcessItem(LuceneQueueItem item)
    {
    }


    /// <inheritdoc />
    protected override int ProcessItems(IEnumerable<LuceneQueueItem> items)
    {
        var itemList = items.ToList();

        if (itemList.Count == 0)
        {
            return 0;
        }

        return ReplayAndProcess(itemList, luceneTaskProcessor, webFarmService, IsSharedStorage, ResolveDefaultProcessor).GetAwaiter().GetResult();
    }


    /// <summary>
    /// Replays the items to the other web farm servers where needed, then processes them on this server.
    /// </summary>
    internal static Task<int> ReplayAndProcess(IReadOnlyCollection<LuceneQueueItem> itemList, ILuceneTaskProcessor processor, IWebFarmService webFarmService, Func<string, bool> isSharedStorage, Func<DefaultLuceneTaskProcessor?> defaultProcessor)
    {
        var task = CreateReplayTask(itemList, isSharedStorage);
        if (task is not null)
        {
            task.CreatorName = webFarmService.ServerName;
            webFarmService.CreateTask(task);
        }

        return Process(itemList, processor, defaultProcessor);
    }


    /// <summary>
    /// Processes the items with <paramref name="processor"/>. A processor other than the default one gets them
    /// through <see cref="ForProcessor"/>; the end-of-rebuild markers, which it does not get, then go to the default
    /// processor, which publishes each complete rebuild.
    /// </summary>
    internal static async Task<int> Process(IReadOnlyCollection<LuceneQueueItem> items, ILuceneTaskProcessor processor, Func<DefaultLuceneTaskProcessor?> defaultProcessor)
    {
        if (processor is DefaultLuceneTaskProcessor)
        {
            return await processor.ProcessLuceneTasks(items, CancellationToken.None);
        }

        int count;
        try
        {
            count = await processor.ProcessLuceneTasks(ForProcessor(items, processor), CancellationToken.None);
        }
        catch when (defaultProcessor() is { } stopper)
        {
            // The custom processor may have failed before passing the items on: their rebuilds must not be
            // published without them.
            stopper.StopRebuildsOf(items, null);
            throw;
        }

        var rebuildEnds = items.Where(x => x.IsRebuildEnd).ToList();
        if (rebuildEnds.Count > 0 && defaultProcessor() is { } fallback)
        {
            count += await fallback.ProcessLuceneTasks(rebuildEnds, CancellationToken.None);
        }

        return count;
    }


    /// <summary>
    /// The default task processor, registered even when a custom <see cref="ILuceneTaskProcessor"/> replaces it.
    /// </summary>
    internal static DefaultLuceneTaskProcessor? ResolveDefaultProcessor() => Service.Resolve<DefaultLuceneTaskProcessor>();


    /// <summary>
    /// Returns the items as <paramref name="processor"/> expects them. A processor other than the default one gets
    /// no end-of-rebuild markers (their item is <see langword="null"/>). The rebuild ids stay on the items: they are
    /// internal, so the default processor the items are passed on to still skips the items of a replaced rebuild.
    /// </summary>
    internal static IReadOnlyCollection<LuceneQueueItem> ForProcessor(IReadOnlyCollection<LuceneQueueItem> items, ILuceneTaskProcessor processor)
    {
        if (processor is DefaultLuceneTaskProcessor)
        {
            return items;
        }

        return [.. items.Where(item => !item.IsRebuildEnd)];
    }


    /// <summary>
    /// Builds the web farm task that replays the items to the other servers, or returns <see langword="null"/>
    /// when nothing needs replaying.
    /// </summary>
    /// <remarks>
    /// Only the changes for indexes that are not on shared storage are replayed: there each server keeps its
    /// own copy of the files and must re-apply the writes (and invalidate its own cache). Indexes on shared
    /// storage share their files across the farm, so replaying is redundant and their cache invalidation is
    /// broadcast separately. A single queue flush can mix indexes of both kinds, so partition by index rather
    /// than sampling the first item.
    /// </remarks>
    internal static ProcessLuceneTasksWebFarmTask? CreateReplayTask(IReadOnlyCollection<LuceneQueueItem> itemList, Func<string, bool> isSharedStorage)
    {
        var sharedIndexNames = itemList
            .Select(item => item.IndexName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(isSharedStorage)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var reusableQueueItems = new List<LuceneQueueItemDto<IndexEventReusableItemModel>>();
        var webQueueItems = new List<LuceneQueueItemDto<IndexEventWebPageItemModel>>();
        var rebuildEndItems = new List<LuceneRebuildEndDto>();

        foreach (var item in itemList.Where(x => !sharedIndexNames.Contains(x.IndexName)))
        {
            if (item.IsRebuildEnd)
            {
                rebuildEndItems.Add(new LuceneRebuildEndDto
                {
                    IndexName = item.IndexName,
                    RebuildId = item.RebuildId,
                    RebuildItemCount = item.RebuildItemCount
                });
            }
            else if (item.ItemToIndex.IndexEventItemModelType == IndexEventItemModelType.ReusableItem)
            {
                reusableQueueItems.Add(new LuceneQueueItemDto<IndexEventReusableItemModel>
                {
                    ItemToIndex = (IndexEventReusableItemModel)item.ItemToIndex,
                    TaskType = item.TaskType,
                    IndexName = item.IndexName,
                    RebuildId = item.RebuildId
                });
            }
            else
            {
                webQueueItems.Add(new LuceneQueueItemDto<IndexEventWebPageItemModel>
                {
                    ItemToIndex = (IndexEventWebPageItemModel)item.ItemToIndex,
                    TaskType = item.TaskType,
                    IndexName = item.IndexName,
                    RebuildId = item.RebuildId
                });
            }
        }

        if (webQueueItems.Count == 0 && reusableQueueItems.Count == 0 && rebuildEndItems.Count == 0)
        {
            return null;
        }

        return new ProcessLuceneTasksWebFarmTask
        {
            LuceneWebPageQueueItems = webQueueItems,
            LuceneReusableQueueItems = reusableQueueItems,
            LuceneRebuildEndItems = rebuildEndItems
        };
    }


    private bool IsSharedStorage(string indexName)
        => IsSharedStoragePath(luceneIndexManager.GetIndex(indexName)?.StorageContext.IndexStoragePathRoot ?? string.Empty);


    /// <summary>
    /// Indicates whether the folder is on storage that every web farm server shares (for example Azure Blob
    /// storage, Amazon S3, or a file system provider registered as shared). Then a write or reset is not
    /// replayed to the other servers, and the search cache invalidation is broadcast instead.
    /// </summary>
    internal static bool IsSharedStoragePath(string path) => StorageHelper.IsSharedStorage(path);
}
