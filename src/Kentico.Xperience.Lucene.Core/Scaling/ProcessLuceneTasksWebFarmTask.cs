using CMS.Base;
using CMS.Core;

using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Core.Scaling;

internal class ProcessLuceneTasksWebFarmTask : WebFarmTaskBase
{
    private readonly IEventLogService eventLog;
    private readonly ILuceneTaskProcessor luceneTaskProcessor;
    private readonly Func<DefaultLuceneTaskProcessor?> defaultProcessor;
    public string? CreatorName { get; set; }
    public List<LuceneQueueItemDto<IndexEventWebPageItemModel>>? LuceneWebPageQueueItems { get; set; }
    public List<LuceneQueueItemDto<IndexEventReusableItemModel>>? LuceneReusableQueueItems { get; set; }

    /// <summary>
    /// End-of-rebuild markers. Kept apart from the item lists: a marker has no item, and a server that does
    /// not know this property ignores it.
    /// </summary>
    public List<LuceneRebuildEndDto>? LuceneRebuildEndItems { get; set; }

    public ProcessLuceneTasksWebFarmTask()
        : this(Service.Resolve<IEventLogService>(), Service.Resolve<ILuceneTaskProcessor>(), LuceneQueueWorker.ResolveDefaultProcessor)
    {
    }

    internal ProcessLuceneTasksWebFarmTask(IEventLogService eventLog, ILuceneTaskProcessor luceneTaskProcessor, Func<DefaultLuceneTaskProcessor?> defaultProcessor)
    {
        this.eventLog = eventLog;
        this.luceneTaskProcessor = luceneTaskProcessor;
        this.defaultProcessor = defaultProcessor;
    }

    public override void ExecuteTask()
    {
        string message = $"Server {SystemContext.ServerName} is processing a Process Lucene Tasks task from creator {CreatorName}";
        eventLog.LogInformation("Lucene Process Lucene Tasks Task", "Execute", message);

        LuceneQueueWorker.Process(ToQueueItems(), luceneTaskProcessor, defaultProcessor).GetAwaiter().GetResult();
    }

    internal List<LuceneQueueItem> ToQueueItems()
    {
        var queueItems = (LuceneWebPageQueueItems ?? [])
            .Select(x => new LuceneQueueItem(x.ItemToIndex, x.TaskType, x.IndexName) { RebuildId = x.RebuildId })
            .ToList();
        queueItems.AddRange((LuceneReusableQueueItems ?? [])
            .Select(x => new LuceneQueueItem(x.ItemToIndex, x.TaskType, x.IndexName) { RebuildId = x.RebuildId }));

        // Last: a marker publishes the items of its rebuild, which this task carries before it.
        queueItems.AddRange((LuceneRebuildEndItems ?? [])
            .Select(x => new LuceneQueueItem(null!, LuceneTaskType.PUBLISH_INDEX, x.IndexName)
            {
                RebuildId = x.RebuildId,
                RebuildItemCount = x.RebuildItemCount
            }));

        return queueItems;
    }
}
