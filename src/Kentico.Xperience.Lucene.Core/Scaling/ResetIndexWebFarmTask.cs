using CMS.Base;
using CMS.Core;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

namespace Kentico.Xperience.Lucene.Core.Scaling;

internal class ResetIndexWebFarmTask : WebFarmTaskBase
{
    private readonly IEventLogService eventLog;
    private readonly ILuceneIndexService luceneIndexService;
    private readonly ILuceneIndexManager luceneIndexManager;
    private readonly LuceneIndexSearcherProvider searcherProvider;
    public string? IndexName { get; set; }
    public string? CreatorName { get; set; }

    /// <summary>
    /// The id of the rebuild that reset the index. Each server writes it to its own copy of the index, so the
    /// rebuild items replayed to it pass its rebuild id check. <see langword="null"/> when the task comes from
    /// a server that does not send rebuild ids; the reset then works as before.
    /// </summary>
    public Guid? RebuildId { get; set; }

    public ResetIndexWebFarmTask()
        : this(
            Service.Resolve<IEventLogService>(),
            Service.Resolve<ILuceneIndexService>(),
            Service.Resolve<ILuceneIndexManager>(),
            Service.Resolve<LuceneIndexSearcherProvider>())
    {
    }

    internal ResetIndexWebFarmTask(
        IEventLogService eventLog,
        ILuceneIndexService luceneIndexService,
        ILuceneIndexManager luceneIndexManager,
        LuceneIndexSearcherProvider searcherProvider)
    {
        this.eventLog = eventLog;
        this.luceneIndexService = luceneIndexService;
        this.luceneIndexManager = luceneIndexManager;
        this.searcherProvider = searcherProvider;
    }

    public override void ExecuteTask()
    {
        string message = $"Server {SystemContext.ServerName} is processing a Reset Index task from creator {CreatorName}";
        eventLog.LogInformation("Lucene Reset Index Task", "Execute", message);

        var luceneIndex = luceneIndexManager.GetRequiredIndex(IndexName!);

        IndexWriteGate.Run(luceneIndex, () => Reset(luceneIndex));
    }


    private void Reset(LuceneIndex luceneIndex)
    {
        string root = luceneIndex.StorageContext.IndexStoragePathRoot;

        // Two servers can start rebuilds at nearly the same time, and each server receives the other's reset after
        // its own. Every server keeps the newer rebuild, so they all end up with the same one.
        if (RebuildId is { } rebuildId
            && LuceneRebuildIdFile.Read(root) is { } current
            && LuceneRebuildIdFile.IsNewer(current, rebuildId))
        {
            eventLog.LogInformation("Kentico.Xperience.Lucene", "INDEX_REBUILD_SUPERSEDED",
                $"Server {SystemContext.ServerName} ignored the reset of index [{luceneIndex.IndexName}] for rebuild {rebuildId} from {CreatorName}: the newer rebuild {current} already started.");
            return;
        }

        // Drop this server's cached searcher before the reset and wait for in-flight searches to release it -
        // the reset moves older generations to the trash, which fails while a cached reader holds handles
        // inside a folder. Invalidated locally only: every server runs this task itself.
        if (!searcherProvider.InvalidateAndWait(luceneIndex.IndexName, LuceneIndexSearcherProvider.ReaderReleaseTimeout))
        {
            eventLog.LogWarning("Lucene Reset Index Task", $"{nameof(ResetIndexWebFarmTask)}.{nameof(ExecuteTask)}",
                $"A search over index '{luceneIndex.IndexName}' was still in flight on server {SystemContext.ServerName} when the reset started; its folders may still be locked.");
        }

        // The id first: a rebuild that checks it from now on stops, before the reset replaces its generation. A reset
        // from a server that sends no id gets a random (version 4) id here, so earlier rebuilds and their
        // abandonment don't apply. It is never newer than a real rebuild id, so it never makes this server ignore a
        // later real reset.
        var id = RebuildId ?? Guid.NewGuid();
        LuceneRebuildIdFile.Write(root, id);
        LuceneRebuildAbandonment.Clear(root);

        try
        {
            luceneIndexService.ResetIndex(luceneIndex);
        }
        catch
        {
            // Its replayed items would go to the generation of the previous, unfinished rebuild.
            LuceneRebuildAbandonment.AbandonAfterFailedReset(root, id);
            throw;
        }
    }
}
