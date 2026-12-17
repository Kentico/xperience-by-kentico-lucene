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

        var batches = queueItems.Batch(maximumBatchSize);

        foreach (var batch in batches)
        {
            await ProcessLuceneBatch(batch, batchResults, cancellationToken);
        }

        foreach (var (index, rebuildId) in batchResults.PublishedIndices)
        {
            // A newer rebuild may have started while this run was busy.
            if (rebuildId is { } id && IsSuperseded(index, id))
            {
                LogSuperseded(index, id);
                rebuilds.TryRemove(id, out _);
                continue;
            }

            // A publish changes the published generation, so it always needs invalidating.
            batchResults.ModifiedIndices.Add(index);

            try
            {
                var storage = index.StorageContext.GetNextOrOpenNextGeneration();

                // Publishing renames the generation folders, which fails while a cached reader holds handles
                // inside them, so release them first and wait for in-flight searches to let go. The post-loop
                // invalidation below still runs - it is what makes the newly published generation visible.
                if (!searchCacheInvalidator.InvalidateAndWaitForRelease(index))
                {
                    eventLogService.LogWarning(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks),
                        $"A search over index '{index.IndexName}' was still in flight when publishing started; its folders may still be locked.");
                }

                index.StorageContext.PublishIndex(storage);

                eventLogService.LogInformation(EVENT_SOURCE, "INDEX_PUBLISH",
                    $"Published generation {storage.Generation} of index [{index.IndexName}]{FormatRebuild(rebuildId)}.");
            }
            catch (Exception ex)
            {
                // Keep publishing the remaining indexes - one locked folder must not leave the others
                // unpublished as well.
                eventLogService.LogException(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks), ex,
                    $"Could not publish index '{index.IndexName}'.");
            }
        }

        // Drop the cached searcher for every index that changed (in-place upserts/deletes from page
        // publishes as well as newly published generations) so subsequent searches read the new commit.
        foreach (var index in batchResults.ModifiedIndices)
        {
            searchCacheInvalidator.Invalidate(index);
        }

        return batchResults.SuccessfulOperations;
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

                await ProcessIndexGroup(index, [.. group], previousBatchResults, cancellationToken);
            }
            catch (Exception ex)
            {
                eventLogService.LogException(nameof(DefaultLuceneTaskProcessor), nameof(ProcessLuceneTasks), ex);
            }
        }
    }

    private async Task ProcessIndexGroup(LuceneIndex index, List<LuceneQueueItem> items, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        // Read the rebuild id file once per batch: items of an older rebuild are dropped.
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

        var events = items.Where(x => !x.IsRebuildItem && !x.IsRebuildEnd).ToList();
        var rebuildItems = items.Where(x => x.IsRebuildItem && IsCurrent(x)).ToList();
        var rebuildEnds = items.Where(x => x.IsRebuildEnd).ToList();

        bool modified = await WriteEvents(index, events, results, cancellationToken);

        await WriteRebuildItems(index, rebuildItems.Where(x => x.RebuildId is null).ToList(), LuceneWriteTarget.LegacyRebuild, results, cancellationToken);
        foreach (var rebuild in rebuildItems.Where(x => x.RebuildId is not null).GroupBy(x => x.RebuildId!.Value))
        {
            await WriteRebuildItems(index, [.. rebuild], LuceneWriteTarget.Rebuild, results, cancellationToken);
        }

        if (modified && !results.ModifiedIndices.Any(x => x.IndexName == index.IndexName))
        {
            results.ModifiedIndices.Add(index);
        }

        // A rebuild without an id publishes as before: any of its items asks for a publish.
        if (rebuildItems.Any(x => x.RebuildId is null) || rebuildEnds.Any(x => x.RebuildId is null))
        {
            RequestPublish(index, null, results);
        }

        foreach (var end in rebuildEnds.Where(x => x.RebuildId is not null))
        {
            CompleteRebuild(index, end, currentRebuildId.Value, results);
        }
    }

    /// <summary>
    /// Writes content events (updates and deletes) to the published generation and to the unpublished
    /// generation of a rebuild in progress.
    /// </summary>
    /// <returns><see langword="true"/> when something was written.</returns>
    private async Task<bool> WriteEvents(LuceneIndex index, List<LuceneQueueItem> events, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        var deletes = events.Where(x => x.TaskType == LuceneTaskType.DELETE).Select(x => x.ItemToIndex).ToList();
        var upserts = new List<Document>();

        foreach (var queueItem in events.Where(x => x.TaskType == LuceneTaskType.UPDATE))
        {
            var (succeeded, document) = await TryGetDocument(queueItem, cancellationToken);
            if (!succeeded)
            {
                continue;
            }

            if (document is not null)
            {
                upserts.Add(document);
            }
            else
            {
                deletes.Add(queueItem.ItemToIndex);
            }
        }

        if (upserts.Count == 0 && deletes.Count == 0)
        {
            return false;
        }

        results.SuccessfulOperations += await Delete(index, deletes, LuceneWriteTarget.Live);
        results.SuccessfulOperations += await Upsert(index, upserts, LuceneWriteTarget.Live, cancellationToken);

        return true;
    }

    /// <summary>
    /// Writes the items of one rebuild to its unpublished generation, counting the items that fail.
    /// </summary>
    private async Task WriteRebuildItems(LuceneIndex index, List<LuceneQueueItem> rebuildItems, LuceneWriteTarget target, LuceneBatchResult results, CancellationToken cancellationToken)
    {
        if (rebuildItems.Count == 0)
        {
            return;
        }

        var progress = rebuildItems[0].RebuildId is { } id ? rebuilds.GetOrAdd(id, _ => new RebuildProgress()) : null;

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
            results.SuccessfulOperations += await Delete(index, deletes, target);
            results.SuccessfulOperations += await Upsert(index, upserts, target, cancellationToken);
        }
        catch
        {
            // None of the documents mapped in this batch reached the index.
            failed += upserts.Count + deletes.Count;
            progress?.AddFailed(failed);
            LogFailedItems(index, failed, rebuildItems.Count);
            throw;
        }

        progress?.AddFailed(failed);
        LogFailedItems(index, failed, rebuildItems.Count);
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
    /// newer rebuild started or every item of the rebuild failed.
    /// </summary>
    private void CompleteRebuild(LuceneIndex index, LuceneQueueItem end, Guid? currentRebuildId, LuceneBatchResult results)
    {
        var rebuildId = end.RebuildId!.Value;

        if (currentRebuildId is { } current && current != rebuildId)
        {
            LogSuperseded(index, rebuildId);
            rebuilds.TryRemove(rebuildId, out _);
            return;
        }

        rebuilds.TryRemove(rebuildId, out var progress);
        int failed = progress?.Failed ?? 0;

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

    private async Task<int> Delete(LuceneIndex index, List<IIndexEventItemModel> items, LuceneWriteTarget target)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        if (luceneClient is DefaultLuceneClient defaultClient)
        {
            defaultClient.DeleteLanguageVariants(index, items, target);
            return 0;
        }

        // A custom client only offers the public delete, which removes every language of the item.
        return await luceneClient.DeleteRecords(items.Select(x => x.ItemGuid.ToString()), index.IndexName);
    }

    private async Task<int> Upsert(LuceneIndex index, List<Document> documents, LuceneWriteTarget target, CancellationToken cancellationToken)
    {
        if (documents.Count == 0)
        {
            return 0;
        }

        if (luceneClient is DefaultLuceneClient defaultClient)
        {
            // The internal path: this run invalidates the cached searcher once, at its end.
            return defaultClient.UpsertDocuments(index, documents, target);
        }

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

        internal int Failed => Volatile.Read(ref failed);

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
