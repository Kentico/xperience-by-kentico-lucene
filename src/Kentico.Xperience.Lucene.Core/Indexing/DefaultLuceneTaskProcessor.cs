using System.Collections.Concurrent;

using CMS.Base;
using CMS.Core;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Documents.Extensions;

using Microsoft.Extensions.DependencyInjection;

namespace Kentico.Xperience.Lucene.Core.Indexing;

internal class LuceneBatchResult
{
    internal int SuccessfulOperations { get; set; } = 0;

    /// <summary>
    /// Indices to publish at the end of the run, each with the id of the rebuild that asked for it
    /// (<see langword="null"/> for a rebuild without an id).
    /// </summary>
    internal Dictionary<LuceneIndex, Guid?> PublishedIndices { get; set; } = [];

    /// <summary>
    /// Rebuilds whose end-of-rebuild marker this run handled.
    /// </summary>
    internal HashSet<Guid> CompletedRebuilds { get; } = [];

    /// <summary>
    /// Indices whose contents were changed in place by this run (upserts/deletes from page publishes,
    /// updates, deletes, ...). Their cached searchers must be invalidated so subsequent searches see the
    /// new commit, even when no new generation is published.
    /// </summary>
    internal HashSet<LuceneIndex> ModifiedIndices { get; set; } = [];
}

internal class DefaultLuceneTaskProcessor : ILuceneTaskProcessor
{
    private const string EVENT_SOURCE = "Kentico.Xperience.Lucene";

    private readonly IWebPageUrlRetriever urlRetriever;
    private readonly IServiceProvider serviceProvider;
    private readonly ILuceneClient luceneClient;
    private readonly IEventLogService eventLogService;
    private readonly ILuceneIndexManager indexManager;
    private readonly LuceneSearchCacheInvalidator searchCacheInvalidator;

    /// <summary>
    /// Progress of the rebuilds whose items are being processed, by rebuild id. Kept across runs: the items of
    /// one rebuild usually span several runs.
    /// </summary>
    private readonly ConcurrentDictionary<Guid, RebuildProgress> rebuilds = new();

    public DefaultLuceneTaskProcessor(
        ILuceneClient luceneClient,
        IEventLogService eventLogService,
        IWebPageUrlRetriever urlRetriever,
        IServiceProvider serviceProvider,
        ILuceneIndexManager indexManager,
        LuceneSearchCacheInvalidator searchCacheInvalidator)
    {
        this.luceneClient = luceneClient;
        this.eventLogService = eventLogService;
        this.urlRetriever = urlRetriever;
        this.serviceProvider = serviceProvider;
        this.indexManager = indexManager;
        this.searchCacheInvalidator = searchCacheInvalidator;
    }

    /// <inheritdoc />
    public async Task<int> ProcessLuceneTasks(IEnumerable<LuceneQueueItem> queueItems, CancellationToken cancellationToken, int maximumBatchSize = 100)
    {
        // The queue worker runs on one long-lived thread: read current storage metadata on each run.
        StorageMetadataCache.Clear();

        LuceneBatchResult batchResults = new();

        var items = queueItems as IReadOnlyCollection<LuceneQueueItem> ?? [.. queueItems];

        try
        {
            foreach (var batch in items.Batch(maximumBatchSize))
            {
                await ProcessLuceneBatch(batch, batchResults, cancellationToken);

                // Content changes become visible after their batch, not after the whole run, which can be long when
                // it also writes many rebuild items.
                InvalidateModified(batchResults);
            }

            foreach (var (index, rebuildId) in batchResults.PublishedIndices.ToList())
            {
                try
                {
                    // After any batch of this index another run is processing, so its cancellation or failure is
                    // recorded first. No reset or write of this process can run between the rebuild id check and the
                    // publish.
                    await IndexWriteGate.RunProcessingAsync(index, () =>
                    {
                        IndexWriteGate.Run(index, () =>
                        {
                            // A strategy need not observe the token, and the gates may have been held: do not publish
                            // after a cancellation.
                            cancellationToken.ThrowIfCancellationRequested();
                            Publish(index, rebuildId, batchResults);
                        });
                        return Task.CompletedTask;
                    }, cancellationToken);
                }
                catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
                {
                    // Keep publishing the remaining indexes - one locked folder must not leave the others
                    // unpublished as well.
                    eventLogService.LogException(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks), ex,
                        $"Could not publish index '{index.IndexName}'.");
                }

                // Handled: not reported as skipped if a later publish is canceled.
                batchResults.PublishedIndices.Remove(index);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try
            {
                StopCanceledRebuilds(items, batchResults);
            }
            finally
            {
                // Changes written before the cancellation are visible.
                InvalidateModified(batchResults);
            }

            throw;
        }

        // Newly published generations.
        InvalidateModified(batchResults);

        return batchResults.SuccessfulOperations;
    }

    /// <summary>
    /// Drops the cached searcher of every index changed since the last call, so searches read the new commit.
    /// </summary>
    private void InvalidateModified(LuceneBatchResult results)
    {
        foreach (var index in results.ModifiedIndices)
        {
            try
            {
                searchCacheInvalidator.Invalidate(index);
            }
            catch (Exception ex)
            {
                // Indexing goes on: the next invalidation of the index makes the change visible.
                eventLogService.LogException(EVENT_SOURCE, "INDEX_INVALIDATE_FAILED", ex,
                    $"Could not refresh the searcher of index [{index.IndexName}].");
            }
        }

        results.ModifiedIndices.Clear();
    }

    /// <summary>
    /// After a canceled run: keeps every rebuild with items in the run whose end marker the run did not handle
    /// from being published (some of its items may not have been processed), and logs the publishes the run skips.
    /// </summary>
    private void StopCanceledRebuilds(IReadOnlyCollection<LuceneQueueItem> items, LuceneBatchResult results)
    {
        StopRebuildsOf(items, results);

        foreach (var (index, rebuildId) in results.PublishedIndices)
        {
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_FAILED",
                $"Processing was canceled before index [{index.IndexName}] was published{FormatRebuild(rebuildId)}. Search keeps the previously published index. Rebuild the index again.");
        }
    }

    /// <summary>
    /// Keeps the rebuilds that <paramref name="items"/>, which may not all have been processed, belong to from being
    /// published: every rebuild with items among them whose end marker <paramref name="results"/> did not handle,
    /// and, for content events and items of rebuilds without an id, the rebuild in progress of their index. Called
    /// after a cancellation, and when a custom processor fails.
    /// </summary>
    /// <remarks>
    /// Needs no storage listing: the abandonment is recorded even when the storage fails.
    /// </remarks>
    internal void StopRebuildsOf(IEnumerable<LuceneQueueItem> items, LuceneBatchResult? results)
    {
        var list = items.ToList();

        var unfinished = list
            .Where(x => x.IsRebuildItem && x.RebuildId is { } id && results?.CompletedRebuilds.Contains(id) != true)
            .Select(x => (x.IndexName, Id: x.RebuildId!.Value))
            .Distinct();

        foreach (var (indexName, id) in unfinished)
        {
            rebuilds.GetOrAdd(id, _ => new RebuildProgress()).MarkIncomplete();

            if (indexManager.GetIndex(indexName) is { } index)
            {
                AbandonLegacyRebuild(index, id);
            }
        }

        // Content events, and items of rebuilds without an id, may not have reached the rebuild in progress.
        var withoutId = list
            .Where(x => !x.IsRebuildEnd && !(x.IsRebuildItem && x.RebuildId is not null))
            .Select(x => x.IndexName)
            .Distinct();

        foreach (string indexName in withoutId)
        {
            if (indexManager.GetIndex(indexName) is { } index)
            {
                AbandonLegacyRebuild(index, ReadRebuildId(index));
            }
        }
    }

    private void Publish(LuceneIndex index, Guid? rebuildId, LuceneBatchResult results)
    {
        // Another run may have been canceled with items of this rebuild after this run handled its end marker.
        if (rebuildId is { } incompleteId && rebuilds.TryGetValue(incompleteId, out var progress) && progress.IsIncomplete)
        {
            rebuilds.TryRemove(incompleteId, out _);
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_FAILED",
                $"Processing of rebuild {incompleteId} of index [{index.IndexName}] was canceled, or a batch of its items could not be written, before all its items were indexed. The rebuilt index was not published; search keeps the previously published index. Rebuild the index again.");
            return;
        }

        // A newer rebuild may have started while this run was busy.
        if (rebuildId is { } id && IsSuperseded(index, id))
        {
            LogSuperseded(index, id);
            rebuilds.TryRemove(id, out _);
            return;
        }

        // A content change or a batch of items could not be written to it. Throws when that can't be checked: not
        // published then either.
        string root = index.StorageContext.IndexStoragePathRoot;
        bool abandoned = rebuildId is { } checkedId
            ? LuceneRebuildAbandonment.IsAbandoned(root, checkedId)
            : LuceneRebuildAbandonment.IsCurrentAbandoned(root, LuceneRebuildIdFile.Read(root));
        if (abandoned)
        {
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_ABANDONED",
                $"The rebuild of index [{index.IndexName}]{FormatRebuild(rebuildId)} was not published: a change could not be written to it. Search keeps the previously published index. Rebuild the index again.");
            return;
        }

        // A publish changes the published generation, so it always needs invalidating.
        MarkModified(index, results);

        var storage = index.StorageContext.GetNextOrOpenNextGeneration();

        // Publishing renames the generation folders, which fails while a cached reader holds handles
        // inside them, so release them first and wait for in-flight searches to let go. The post-loop
        // invalidation still runs - it is what makes the newly published generation visible.
        if (!searchCacheInvalidator.InvalidateAndWaitForRelease(index))
        {
            eventLogService.LogWarning(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks),
                $"A search over index '{index.IndexName}' was still in flight when publishing started; its folders may still be locked.");
        }

        index.StorageContext.PublishIndex(storage);

        eventLogService.LogInformation(EVENT_SOURCE, "INDEX_PUBLISH",
            $"Published generation {storage.Generation} of index [{index.IndexName}]{FormatRebuild(rebuildId)}.");
    }

    private async Task ProcessLuceneBatch(IEnumerable<LuceneQueueItem> queueItems, LuceneBatchResult previousBatchResults, CancellationToken cancellationToken)
    {
        var groups = queueItems.GroupBy(item => item.IndexName);

        foreach (var group in groups)
        {
            try
            {
                if (indexManager.GetIndex(group.Key) is not { } index)
                {
                    eventLogService.LogError(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks), "Index instance not exists");
                    continue;
                }

                // Another run (a web farm replay or the queue worker) may be processing items of the same index.
                await IndexWriteGate.RunProcessingAsync(index, () => ProcessIndexGroup(index, [.. group], previousBatchResults, cancellationToken), cancellationToken);
            }
            catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
            {
                eventLogService.LogException(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks), ex);
            }
        }
    }

    private async Task ProcessIndexGroup(LuceneIndex index, List<LuceneQueueItem> items, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        // Read the rebuild id file once per batch: items of an older rebuild are dropped. Writes check it again.
        var currentRebuildId = new Lazy<Guid?>(() => ReadRebuildId(index));
        bool IsCurrent(LuceneQueueItem item)
        {
            if (item.RebuildId is not { } id)
            {
                // Not a rebuild item, or one from a server that sends no rebuild id: processed as before.
                return true;
            }

            if (currentRebuildId.Value is { } current && current != id)
            {
                LogSuperseded(index, id);
                return false;
            }

            return true;
        }

        try
        {
            await ProcessSegments(index, items, IsCurrent, currentRebuildId, results, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Recorded while this run still holds the index, so a run waiting for it can't publish these rebuilds.
            StopRebuildsOf(items, results);
            throw;
        }
    }

    private async Task ProcessSegments(LuceneIndex index, List<LuceneQueueItem> items, Func<LuceneQueueItem, bool> isCurrent, Lazy<Guid?> currentRebuildId, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        // In queue order: a content event queued after a rebuild item of the same item is the newer change, so it
        // must be written after it.
        foreach (var segment in SplitByKind(items))
        {
            // A strategy need not observe the token.
            cancellationToken.ThrowIfCancellationRequested();

            var first = segment[0];

            if (first.IsRebuildEnd)
            {
                foreach (var end in segment)
                {
                    if (end.RebuildId is null)
                    {
                        // A rebuild without an id publishes as before.
                        RequestPublish(index, null, results);
                    }
                    else
                    {
                        CompleteRebuild(index, end, currentRebuildId.Value, results);
                    }
                }
            }
            else if (first.IsRebuildItem && first.RebuildId is { } rebuildId)
            {
                if (!await WriteRebuildItems(index, [.. segment.Where(isCurrent)], LuceneWriteTarget.Rebuild, rebuildId, results, cancellationToken))
                {
                    // A whole batch is missing, not single items: the rebuild must not be published without it,
                    // also after a restart.
                    rebuilds.GetOrAdd(rebuildId, _ => new RebuildProgress()).MarkIncomplete();
                    AbandonLegacyRebuild(index, rebuildId);
                }
            }
            else if (first.IsRebuildItem)
            {
                // A rebuild without an id publishes as before: any of its items asks for a publish. When its items
                // could not be written, it must not be published without them. The id is read before the write, so
                // a reset during it does not abandon the new rebuild.
                var legacyRebuildId = currentRebuildId.Value;
                if (await WriteRebuildItems(index, segment, LuceneWriteTarget.LegacyRebuild, null, results, cancellationToken))
                {
                    RequestPublish(index, null, results);
                }
                else
                {
                    // The id read when the batch started: a reset since then started a rebuild that is not affected.
                    AbandonLegacyRebuild(index, legacyRebuildId);
                }
            }
            else
            {
                await WriteEvents(index, segment, results, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Splits the items into runs of the same kind (content events, items of one rebuild, end-of-rebuild markers),
    /// keeping their queue order.
    /// </summary>
    private static IEnumerable<List<LuceneQueueItem>> SplitByKind(List<LuceneQueueItem> items)
    {
        static (int Kind, Guid? RebuildId) KindOf(LuceneQueueItem item)
        {
            if (item.IsRebuildEnd)
            {
                return (2, null);
            }

            return item.IsRebuildItem ? (1, item.RebuildId) : (0, null);
        }

        List<LuceneQueueItem>? segment = null;

        foreach (var item in items)
        {
            if (segment is not null && KindOf(segment[0]) != KindOf(item))
            {
                yield return segment;
                segment = null;
            }

            segment ??= [];
            segment.Add(item);
        }

        if (segment is not null)
        {
            yield return segment;
        }
    }

    /// <summary>
    /// Writes content events (updates and deletes) to the published generation and to the unpublished
    /// generation of a rebuild in progress. A write failure is logged; the rest of the batch is still processed.
    /// </summary>
    private async Task WriteEvents(LuceneIndex index, List<LuceneQueueItem> events, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        // Registered before writing: a delete can reach the index even when the upsert after it fails.
        MarkModified(index, results);

        // Read before writing: a reset during a failed write must not abandon the new rebuild.
        var rebuildIdBeforeWrite = luceneClient is DefaultLuceneClient ? null : ReadRebuildId(index);

        // Deletes are written before updates, so only one change per item and language is written: the last one in
        // queue order whose document could be built. An update followed by a delete removes the item; a delete
        // followed by an update that fails still removes it.
        var changes = new Dictionary<(Guid, string), (IIndexEventItemModel Item, Document? Document)>();

        foreach (var queueItem in events)
        {
            var key = (queueItem.ItemToIndex.ItemGuid, queueItem.ItemToIndex.LanguageName);

            if (queueItem.TaskType == LuceneTaskType.DELETE)
            {
                changes[key] = (queueItem.ItemToIndex, null);
                continue;
            }

            var (succeeded, document) = await TryGetDocument(queueItem, cancellationToken);
            if (succeeded)
            {
                // A document of null removes the item, as a delete does.
                changes[key] = (queueItem.ItemToIndex, document);
            }
        }

        var deletes = changes.Values.Where(x => x.Document is null).Select(x => x.Item).ToList();
        var upserts = changes.Values.Where(x => x.Document is not null).Select(x => x.Document!).ToList();

        // Each attempted on its own: a failed delete must not keep the updates from the rebuild in progress.
        try
        {
            results.SuccessfulOperations += await Delete(index, deletes, LuceneWriteTarget.Live, null);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            eventLogService.LogException(EVENT_SOURCE, "INDEX_WRITE_FAILED", ex,
                $"Could not write {deletes.Count} deletes to index [{index.IndexName}].");
            AbandonAfterCustomClientFailure(index, rebuildIdBeforeWrite);
        }

        try
        {
            results.SuccessfulOperations += await Upsert(index, upserts, LuceneWriteTarget.Live, null, cancellationToken);
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            eventLogService.LogException(EVENT_SOURCE, "INDEX_WRITE_FAILED", ex,
                $"Could not write {upserts.Count} content changes to index [{index.IndexName}].");
            AbandonAfterCustomClientFailure(index, rebuildIdBeforeWrite);
        }
    }

    /// <summary>
    /// After a content change failed in a custom <see cref="ILuceneClient"/>: it may have failed before reaching the
    /// default client, so the rebuild in progress may lack the change. The default client abandons it itself.
    /// </summary>
    private void AbandonAfterCustomClientFailure(LuceneIndex index, Guid? rebuildId)
    {
        if (luceneClient is DefaultLuceneClient)
        {
            return;
        }

        try
        {
            if (index.StorageContext.TryGetUnpublishedIndex() is null)
            {
                return;
            }
        }
        catch (Exception)
        {
            // Unknown whether a rebuild is in progress: abandon it to be safe.
        }

        AbandonLegacyRebuild(index, rebuildId);
    }

    /// <summary>
    /// Stops the rebuild in progress, whose items carry no id, from being published.
    /// </summary>
    private void AbandonLegacyRebuild(LuceneIndex index, Guid? rebuildId)
    {
        try
        {
            LuceneRebuildAbandonment.Abandon(index.StorageContext.IndexStoragePathRoot, rebuildId);
        }
        catch (Exception ex)
        {
            // Recorded in this process anyway.
            eventLogService.LogException(EVENT_SOURCE, "INDEX_REBUILD_ABANDONED", ex,
                $"Could not record the abandoned rebuild of index [{index.IndexName}] in its storage folder. This process still does not publish it.");
        }
    }

    /// <summary>
    /// Writes the items of one rebuild to its unpublished generation, counting the items that fail. Returns
    /// <see langword="false"/> when the documents could not be written.
    /// </summary>
    private async Task<bool> WriteRebuildItems(LuceneIndex index, List<LuceneQueueItem> rebuildItems, LuceneWriteTarget target, Guid? rebuildId, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        if (rebuildItems.Count == 0)
        {
            return true;
        }

        var progress = rebuildId is { } id ? rebuilds.GetOrAdd(id, _ => new RebuildProgress()) : null;
        progress?.AddProcessed(rebuildItems.Count);

        var deletes = new List<IIndexEventItemModel>();
        var upserts = new List<Document>();
        int failed = 0;

        foreach (var queueItem in rebuildItems)
        {
            var (succeeded, document) = await TryGetDocument(queueItem, cancellationToken);
            if (!succeeded)
            {
                failed++;
            }
            else if (document is not null)
            {
                upserts.Add(document);
            }
            else
            {
                deletes.Add(queueItem.ItemToIndex);
            }
        }

        try
        {
            results.SuccessfulOperations += await Delete(index, deletes, target, rebuildId);
            results.SuccessfulOperations += await Upsert(index, upserts, target, rebuildId, cancellationToken);
        }
        catch (RebuildSupersededException ex)
        {
            // A newer rebuild started after this batch began: these items are not part of it.
            LogSuperseded(index, ex.RebuildId);
            return true;
        }
        catch (Exception ex) when (!IsCancellation(ex, cancellationToken))
        {
            // None of the documents mapped in this batch reached the index.
            failed += upserts.Count + deletes.Count;
            eventLogService.LogException(EVENT_SOURCE, "INDEX_REBUILD_WRITE_FAILED", ex,
                $"Could not write {upserts.Count + deletes.Count} rebuild items to index [{index.IndexName}].");
            progress?.AddFailed(failed);
            LogFailedItems(index, failed, rebuildItems.Count);
            return false;
        }

        progress?.AddFailed(failed);
        LogFailedItems(index, failed, rebuildItems.Count);
        return true;
    }

    private void LogFailedItems(LuceneIndex index, int failed, int total)
    {
        if (failed > 0)
        {
            eventLogService.LogWarning(EVENT_SOURCE, "INDEX_REBUILD_ITEMS_FAILED",
                $"{failed} of {total} rebuild items of index [{index.IndexName}] in this batch could not be indexed. See the preceding errors.");
        }
    }

    /// <summary>
    /// Handles the end-of-rebuild marker of a rebuild that has an id: publishes the rebuilt generation, unless a
    /// newer rebuild started, some of its items were not processed, or every item of the rebuild failed.
    /// </summary>
    private void CompleteRebuild(LuceneIndex index, LuceneQueueItem end, Guid? currentRebuildId, LuceneBatchResult results)
    {
        var rebuildId = end.RebuildId!.Value;
        results.CompletedRebuilds.Add(rebuildId);

        if (currentRebuildId is { } current && current != rebuildId)
        {
            LogSuperseded(index, rebuildId);
            rebuilds.TryRemove(rebuildId, out _);
            return;
        }

        rebuilds.TryRemove(rebuildId, out var progress);
        int failed = progress?.Failed ?? 0;

        if (progress?.IsIncomplete == true)
        {
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_FAILED",
                $"Processing of rebuild {rebuildId} of index [{index.IndexName}] was canceled, or a batch of its items could not be written, before all its items were indexed. The rebuilt index was not published; search keeps the previously published index. Rebuild the index again.");
            return;
        }

        int processed = progress?.Processed ?? 0;
        if (processed < end.RebuildItemCount)
        {
            // For example a custom ILuceneTaskProcessor that indexes or drops items itself instead of passing them
            // on, or a marker handled before every batch of the rebuild was: publishing would replace the index with
            // a partial one.
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_FAILED",
                $"Only {processed} of the {end.RebuildItemCount} items of rebuild {rebuildId} of index [{index.IndexName}] reached the default task processor before its end. The rebuilt index was not published; search keeps the previously published index. Rebuild the index again.");
            return;
        }

        if (end.RebuildItemCount > 0 && failed >= end.RebuildItemCount)
        {
            eventLogService.LogError(EVENT_SOURCE, "INDEX_REBUILD_FAILED",
                $"Every item ({end.RebuildItemCount}) of rebuild {rebuildId} of index [{index.IndexName}] failed. The rebuilt index was not published; search keeps the previously published index. See the preceding errors.");
            return;
        }

        if (failed > 0)
        {
            eventLogService.LogWarning(EVENT_SOURCE, "INDEX_REBUILD_ITEMS_FAILED",
                $"{failed} of {end.RebuildItemCount} items of rebuild {rebuildId} of index [{index.IndexName}] could not be indexed. The rebuilt index is published without them.");
        }

        RequestPublish(index, rebuildId, results);
    }

    private static void MarkModified(LuceneIndex index, LuceneBatchResult results)
    {
        if (!results.ModifiedIndices.Any(x => x.IndexName == index.IndexName))
        {
            results.ModifiedIndices.Add(index);
        }
    }

    private static bool IsCancellation(Exception ex, CancellationToken cancellationToken) =>
        ex is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private static void RequestPublish(LuceneIndex index, Guid? rebuildId, LuceneBatchResult results)
    {
        var existing = results.PublishedIndices.Keys.FirstOrDefault(x => x.IndexName == index.IndexName);
        if (existing is not null)
        {
            // A rebuild with an id wins over a request without one.
            if (rebuildId is not null)
            {
                results.PublishedIndices[existing] = rebuildId;
            }
            return;
        }

        results.PublishedIndices.Add(index, rebuildId);
    }

    /// <summary>
    /// Indicates whether the rebuild id file names a different rebuild than <paramref name="rebuildId"/>.
    /// </summary>
    private bool IsSuperseded(LuceneIndex index, Guid rebuildId) =>
        ReadRebuildId(index) is { } current && current != rebuildId;

    /// <summary>
    /// Reads the id of the newest rebuild of the index.
    /// </summary>
    /// <remarks>
    /// A missing file and a file that cannot be read both count as "no newer rebuild": the items are processed
    /// as if no rebuild id existed. Dropping a rebuild because of a passing read error would leave it
    /// unpublished for good.
    /// </remarks>
    private Guid? ReadRebuildId(LuceneIndex index)
    {
        try
        {
            return LuceneRebuildIdFile.Read(index.StorageContext.IndexStoragePathRoot);
        }
        catch (Exception ex)
        {
            eventLogService.LogException(EVENT_SOURCE, "INDEX_REBUILD_ID", ex,
                $"Could not read the rebuild id of index [{index.IndexName}]. The rebuild items are processed without checking it.");
            return null;
        }
    }

    private void LogSuperseded(LuceneIndex index, Guid rebuildId)
    {
        var progress = rebuilds.GetOrAdd(rebuildId, _ => new RebuildProgress());
        if (progress.MarkSuperseded())
        {
            eventLogService.LogInformation(EVENT_SOURCE, "INDEX_REBUILD_SUPERSEDED",
                $"Rebuild {rebuildId} of index [{index.IndexName}] was replaced by a newer rebuild. Its remaining items are skipped and it is not published.");
        }
    }

    private static string FormatRebuild(Guid? rebuildId) => rebuildId is { } id ? $" (rebuild {id})" : string.Empty;

    /// <summary>
    /// Maps a queue item to a document, logging a strategy exception instead of throwing it, so one failing item
    /// does not stop the rest of its batch.
    /// </summary>
    private async Task<(bool Succeeded, Document? Document)> TryGetDocument(LuceneQueueItem queueItem, CancellationToken cancellationToken)
    {
        try
        {
            return (true, await GetDocument(queueItem, cancellationToken));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            eventLogService.LogException(EVENT_SOURCE, "INDEX_ITEM_FAILED", ex,
                $"Could not index item {queueItem.ItemToIndex.ItemGuid} ({queueItem.ItemToIndex.LanguageName}) in index [{queueItem.IndexName}].");
            return (false, null);
        }
    }

    private async Task<int> Delete(LuceneIndex index, List<IIndexEventItemModel> items, LuceneWriteTarget target, Guid? rebuildId)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        if (luceneClient is DefaultLuceneClient defaultClient)
        {
            defaultClient.DeleteLanguageVariants(index, items, target, rebuildId);
            return 0;
        }

        // A custom client only offers the public delete, which removes every language of the item. The scope
        // keeps the target when the client passes the call on to the default client.
        using var scope = LuceneWriteScope.Begin(index.IndexName, target, rebuildId);
        return await luceneClient.DeleteRecords(items.Select(x => x.ItemGuid.ToString()), index.IndexName);
    }

    private async Task<int> Upsert(LuceneIndex index, List<Document> documents, LuceneWriteTarget target, Guid? rebuildId, CancellationToken cancellationToken)
    {
        if (documents.Count == 0)
        {
            return 0;
        }

        if (luceneClient is DefaultLuceneClient defaultClient)
        {
            // The internal path: this run invalidates the cached searcher once, at its end.
            return defaultClient.UpsertDocuments(index, documents, target, rebuildId);
        }

        // The scope keeps the target when the client passes the call on to the default client.
        using var scope = LuceneWriteScope.Begin(index.IndexName, target, rebuildId);
        return await luceneClient.UpsertRecords(documents, index.IndexName, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<Document?> GetDocument(LuceneQueueItem queueItem, CancellationToken cancellationToken)
    {
        var luceneIndex = indexManager.GetRequiredIndex(queueItem.IndexName);

        var strategy = serviceProvider.GetRequiredStrategy(luceneIndex);

        var context = new LuceneDocumentMappingContext { IndexName = queueItem.IndexName };
        var data = await strategy.MapToLuceneDocumentOrNull(queueItem.ItemToIndex, context, cancellationToken);

        if (data is null)
        {
            return null;
        }

        await AddBaseProperties(queueItem.ItemToIndex, data);

        return data;
    }

    private async Task AddBaseProperties(IIndexEventItemModel item, Document document)
    {
        document.AddStringField(BaseDocumentProperties.CONTENT_TYPE_NAME, item.ContentTypeName, Field.Store.YES);
        document.AddStringField(BaseDocumentProperties.LANGUAGE_NAME, item.LanguageName, Field.Store.YES);
        document.AddStringField(BaseDocumentProperties.ITEM_GUID, item.ItemGuid.ToString(), Field.Store.YES);

        if (item is IndexEventWebPageItemModel webpageItem && !document.Any(x => string.Equals(x.Name, BaseDocumentProperties.URL, StringComparison.OrdinalIgnoreCase)))
        {
            string url = string.Empty;
            try
            {
                url = (await urlRetriever.Retrieve(webpageItem.WebPageItemTreePath, webpageItem.WebsiteChannelName, webpageItem.LanguageName)).RelativePath;
            }
            catch (Exception)
            {
                // Retrieve can throw an exception when processing a page update LuceneQueueItem
                // and the page was deleted before the update task has processed. In this case, upsert an
                // empty URL
            }

            document.AddStringField(BaseDocumentProperties.URL, url, Field.Store.YES);
        }
    }


    /// <summary>
    /// Counts the failed items of one rebuild across runs.
    /// </summary>
    private sealed class RebuildProgress
    {
        private int failed;
        private int superseded;
        private int incomplete;

        private int processed;

        internal int Failed => Volatile.Read(ref failed);

        /// <summary>The items of the rebuild this processor handled, including the failed ones.</summary>
        internal int Processed => Volatile.Read(ref processed);

        internal void AddProcessed(int count) => Interlocked.Add(ref processed, count);

        /// <summary>Some items were not processed, because processing was canceled.</summary>
        internal bool IsIncomplete => Volatile.Read(ref incomplete) == 1;

        internal void MarkIncomplete() => Volatile.Write(ref incomplete, 1);

        internal void AddFailed(int count)
        {
            if (count > 0)
            {
                Interlocked.Add(ref failed, count);
            }
        }

        /// <summary>Returns <see langword="true"/> the first time only, so "superseded" is logged once.</summary>
        internal bool MarkSuperseded() => Interlocked.Exchange(ref superseded, 1) == 0;
    }
}
