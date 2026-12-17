using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Helpers.Caching.Abstractions;
using CMS.IO;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core.Scaling;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;
using Lucene.Net.Index;
using Lucene.Net.Search;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

using CmsDirectoryInfo = CMS.IO.DirectoryInfo;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Default implementation of <see cref="ILuceneClient"/>.
/// </summary>
internal class DefaultLuceneClient : ILuceneClient
{
    private readonly ILuceneIndexService luceneIndexService;


    private readonly ILuceneSearchService luceneSearchService;


    private readonly IContentQueryExecutor executor;


    private readonly IServiceProvider serviceProvider;


    private readonly IInfoProvider<ContentLanguageInfo> languageProvider;


    private readonly IProgressiveCache cache;


    private readonly IEventLogService log;


    private readonly ICacheAccessor cacheAccessor;


    private readonly ILuceneIndexManager indexManager;


    private readonly IWebFarmService webFarmService;


    private readonly LuceneSearchCacheInvalidator searchCacheInvalidator;


    private readonly LuceneSearchOptions luceneSearchOptions;


    internal const string CACHEKEY_STATISTICS = "Lucene|ListIndices";

    /// <summary>
    /// Number of facet documents written between commits of the taxonomy index.
    /// </summary>
    private const int TAXONOMY_COMMIT_INTERVAL = 1000;


    public DefaultLuceneClient(
        ICacheAccessor cacheAccessor,
        ILuceneIndexService luceneIndexService,
        ILuceneSearchService luceneSearchService,
        IContentQueryExecutor executor,
        IServiceProvider serviceProvider,
        IInfoProvider<ContentLanguageInfo> languageProvider,
        IProgressiveCache cache,
        IEventLogService log,
        ILuceneIndexManager indexManager,
        IWebFarmService webFarmService,
        LuceneSearchCacheInvalidator searchCacheInvalidator,
        IOptions<LuceneSearchOptions> luceneSearchOptions
        )
    {
        this.cacheAccessor = cacheAccessor;
        this.luceneIndexService = luceneIndexService;
        this.luceneSearchService = luceneSearchService;
        this.executor = executor;
        this.serviceProvider = serviceProvider;
        this.languageProvider = languageProvider;
        this.cache = cache;
        this.log = log;
        this.indexManager = indexManager;
        this.webFarmService = webFarmService;
        this.searchCacheInvalidator = searchCacheInvalidator;
        this.luceneSearchOptions = luceneSearchOptions.Value;
    }

    /// <inheritdoc />
    public Task<int> DeleteRecords(IEnumerable<string> itemGuids, string indexName)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            throw new ArgumentNullException(nameof(indexName));
        }

        if (itemGuids == null || !itemGuids.Any())
        {
            return Task.FromResult(0);
        }

        return DeleteRecordsInternal(itemGuids, indexName);
    }


    /// <inheritdoc/>
    public Task<ICollection<LuceneIndexStatisticsModel>> GetStatistics(CancellationToken cancellationToken)
    {
        var stats = indexManager.GetAllIndices().Select(i =>
        {
            var statistics = luceneSearchService.UseSearcher(i, s => new LuceneIndexStatisticsModel()
            {
                Name = i.IndexName,
                Entries = s.IndexReader.NumDocs
            });

            var dir = CmsDirectoryInfo.New(i.StorageContext.IndexStoragePathRoot);
            statistics.UpdatedAt = GetLastWriteTime(dir);
            return statistics;
        }).ToList();

        return Task.FromResult<ICollection<LuceneIndexStatisticsModel>>(stats);
    }

    /// <inheritdoc />
    public Task Rebuild(string indexName, CancellationToken? cancellationToken)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            throw new ArgumentNullException(nameof(indexName));
        }

        var luceneIndex = indexManager.GetRequiredIndex(indexName);
        return RebuildInternal(luceneIndex, cancellationToken);
    }


    /// <inheritdoc />
    public Task<int> UpsertRecords(IEnumerable<Document> documents, string indexName, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            throw new ArgumentNullException(nameof(indexName));
        }

        if (documents == null || !documents.Any())
        {
            return Task.FromResult(0);
        }

        return UpsertRecordsInternal(documents, indexName);
    }

    public async Task<bool> DeleteIndex(LuceneIndex luceneIndex)
    {
        if (!StorageHelper.IsSharedStorage(luceneIndex.StorageContext.IndexStoragePathRoot))
        {
            webFarmService.CreateTask(new DeleteIndexWebFarmTask
            {
                IndexName = luceneIndex.IndexName,
                CreatorName = webFarmService.ServerName
            });
        }

        // Release the cached readers first and wait for them to actually close - their open handles would
        // make the deletion below burn through its retries and fail.
        if (!searchCacheInvalidator.InvalidateAndWaitForRelease(luceneIndex))
        {
            log.LogWarning(
                "Kentico.Xperience.Lucene",
                $"{nameof(DefaultLuceneClient)}.{nameof(DeleteIndex)}",
                $"A search over index [{luceneIndex.IndexName}] was still in flight when the deletion started; its folders may still be locked."
            );
        }

        return await luceneIndex.StorageContext.DeleteIndex();
    }

    private Task<int> DeleteRecordsInternal(IEnumerable<string> itemGuids, string indexName)
    {
        var index = indexManager.GetIndex(indexName);
        if (index != null)
        {
            var booleanQuery = new BooleanQuery();
            foreach (string guid in itemGuids)
            {
                var termQuery = new TermQuery(new Term(nameof(IIndexEventItemModel.ItemGuid), guid));
                booleanQuery.Add(termQuery, Occur.SHOULD); // Match any of the object IDs
            }

            var scope = LuceneWriteScope.For(index.IndexName);
            var target = scope?.Target ?? LuceneWriteTarget.Live;
            DeleteDocuments(index, [booleanQuery], target, scope?.RebuildId);

            // Direct calls are not batched by the task processor, so make the change visible right away. A rebuild
            // write changes only the unpublished generation, which no search reads.
            if (target != LuceneWriteTarget.Rebuild)
            {
                searchCacheInvalidator.Invalidate(index);
            }
        }
        return Task.FromResult(0);
    }


    /// <summary>
    /// Deletes the language variants of items. Used for deletes that come from the queue: a delete or
    /// unpublish event and a strategy that maps an item to <see langword="null"/> concern one language only.
    /// Does not invalidate the cached searcher; the task processor does that once per run.
    /// </summary>
    /// <remarks>An item without a language name is deleted in every language.</remarks>
    internal void DeleteLanguageVariants(LuceneIndex index, IEnumerable<IIndexEventItemModel> items, LuceneWriteTarget target, Guid? rebuildId = null)
    {
        var queries = items
            .Select(item => string.IsNullOrEmpty(item.LanguageName)
                ? (Query)new TermQuery(new Term(nameof(IIndexEventItemModel.ItemGuid), item.ItemGuid.ToString()))
                : new BooleanQuery
                {
                    { new TermQuery(new Term(nameof(IIndexEventItemModel.ItemGuid), item.ItemGuid.ToString())), Occur.MUST },
                    { new TermQuery(new Term(nameof(IIndexEventItemModel.LanguageName), item.LanguageName)), Occur.MUST }
                })
            .ToArray();

        if (queries.Length > 0)
        {
            DeleteDocuments(index, queries, target, rebuildId);
        }
    }


    private void DeleteDocuments(LuceneIndex index, Query[] queries, LuceneWriteTarget target, Guid? rebuildId) =>
        WriteToTargets(index, target, rebuildId, storage => luceneIndexService.UseWriter(index, writer =>
        {
            writer.DeleteDocuments(queries);
            return 0;
        }, storage));


    /// <summary>
    /// Writes to the generations that <paramref name="target"/> names. For <see cref="LuceneWriteTarget.Live"/>
    /// the published generation is written first; a failure on the unpublished one after it is logged, stops the
    /// rebuild in progress from being published, and does not fail the call.
    /// </summary>
    /// <remarks>
    /// Runs inside <see cref="IndexWriteGate"/>, so the generations it picks can't be published or reset by this
    /// process until it is done.
    /// </remarks>
    /// <exception cref="RebuildSupersededException">
    /// <paramref name="target"/> is <see cref="LuceneWriteTarget.Rebuild"/> and a newer rebuild than
    /// <paramref name="rebuildId"/> started. Nothing is written.
    /// </exception>
    private int WriteToTargets(LuceneIndex index, LuceneWriteTarget target, Guid? rebuildId, Func<IndexStorageModel, int> write) =>
        IndexWriteGate.Run(index, () => WriteToTargetsInGate(index, target, rebuildId, write));


    private int WriteToTargetsInGate(LuceneIndex index, LuceneWriteTarget target, Guid? rebuildId, Func<IndexStorageModel, int> write)
    {
        // Other threads and servers may have started or published a rebuild since this thread last looked.
        StorageMetadataCache.Clear();

        var context = index.StorageContext;

        // The id was checked when the batch started; a rebuild may have started since.
        if (target == LuceneWriteTarget.Rebuild
            && rebuildId is { } id
            && TryReadRebuildId(index) is { } current
            && current != id)
        {
            throw new RebuildSupersededException(id);
        }

        IndexStorageModel primary;
        IndexStorageModel? secondary = null;

        try
        {
            if (target == LuceneWriteTarget.Live && context.TryGetPublishedIndex() is { } published)
            {
                primary = published;
                secondary = context.TryGetUnpublishedIndex();
            }
            else if (target == LuceneWriteTarget.Rebuild)
            {
                primary = context.GetNextOrOpenNextGeneration();
            }
            else
            {
                // Nothing published yet, or a rebuild item without an id: the newest generation, as before.
                primary = context.GetLastGeneration(true);
            }
        }
        catch when (target == LuceneWriteTarget.Live)
        {
            // Unknown whether the change reached a rebuild in progress: it must not be published without it.
            AbandonRebuild(index);
            throw;
        }

        int result = 0;
        Exception? primaryFailure = null;

        try
        {
            result = write(primary);
        }
        catch (Exception ex) when (target == LuceneWriteTarget.Live)
        {
            // Still write the rebuild in progress below: it is published later and must have the change.
            primaryFailure = ex;

            if (!primary.IsPublished)
            {
                // Nothing is published yet, so the primary is the rebuild in progress, which now misses the change.
                AbandonRebuild(index);
            }
        }

        if (secondary is not null)
        {
            try
            {
                write(secondary);
            }
            catch (Exception ex)
            {
                log.LogException(
                    "Kentico.Xperience.Lucene",
                    "INDEX_WRITE_UNPUBLISHED",
                    ex,
                    $"Could not write to the unpublished generation {secondary.Generation} of index [{index.IndexName}].");

                // Publishing that generation would lose this change, or bring back a deleted document.
                AbandonRebuild(index);
            }
        }

        if (primaryFailure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(primaryFailure);
        }

        return result;
    }

    /// <summary>
    /// Resets the index for rebuild <paramref name="rebuildId"/>. When the reset fails, the rebuild is abandoned: its
    /// items would go to the generation of the previous, unfinished rebuild.
    /// </summary>
    private void ResetOrAbandon(LuceneIndex luceneIndex, Guid rebuildId)
    {
        try
        {
            luceneIndexService.ResetIndex(luceneIndex);
        }
        catch
        {
            LuceneRebuildAbandonment.AbandonAfterFailedReset(luceneIndex.StorageContext.IndexStoragePathRoot, rebuildId);
            throw;
        }
    }

    /// <summary>
    /// Reads the id of the newest rebuild of the index, or <see langword="null"/> when there is none or it can't be
    /// read: as in the task processor, a passing read error does not drop the batch of a rebuild.
    /// </summary>
    private Guid? TryReadRebuildId(LuceneIndex index)
    {
        try
        {
            return LuceneRebuildIdFile.Read(index.StorageContext.IndexStoragePathRoot);
        }
        catch (Exception ex)
        {
            log.LogException("Kentico.Xperience.Lucene", "INDEX_REBUILD_ID", ex,
                $"Could not read the rebuild id of index [{index.IndexName}]. The rebuild items are written without checking it.");
            return null;
        }
    }

    /// <summary>
    /// Stops the rebuild in progress from being published (see <see cref="LuceneRebuildAbandonment"/>). It does not
    /// change the rebuild id, so the order of rebuilds stays as it is. Search keeps the published generation until
    /// the index is rebuilt again.
    /// </summary>
    private void AbandonRebuild(LuceneIndex index)
    {
        string root = index.StorageContext.IndexStoragePathRoot;

        Guid? rebuildId;
        try
        {
            // No id: a rebuild from a server that does not send them. Then every rebuild is abandoned until a new
            // one starts, which records an id.
            rebuildId = LuceneRebuildIdFile.Read(root);
        }
        catch (Exception ex)
        {
            // Unknown which rebuild runs: abandon every rebuild until a new one starts.
            log.LogException("Kentico.Xperience.Lucene", "INDEX_REBUILD_ID", ex,
                $"Could not read the rebuild id of index [{index.IndexName}]. Every rebuild of it is abandoned until a new one starts.");
            rebuildId = null;
        }

        try
        {
            LuceneRebuildAbandonment.Abandon(root, rebuildId);
        }
        catch (Exception ex)
        {
            // Recorded in this process anyway, so this process does not publish it.
            log.LogException("Kentico.Xperience.Lucene", "INDEX_REBUILD_ABANDONED", ex,
                $"Could not record the abandoned rebuild of index [{index.IndexName}] in its storage folder. This process still does not publish it.");
        }

        log.LogError(
            "Kentico.Xperience.Lucene",
            "INDEX_REBUILD_ABANDONED",
            $"Rebuild {(rebuildId is { } id ? id.ToString() : "in progress")} of index [{index.IndexName}] will not be published: a content change could not be written to it. Search keeps the published index. Rebuild the index again.");
    }


    private async Task RebuildInternal(LuceneIndex luceneIndex, CancellationToken? cancellationToken)
    {
        // Check the languages before anything is reset: a missing language only fails the content query,
        // which runs after the reset has already removed the published generation on every server.
        await EnsureIndexLanguagesExist(luceneIndex);

        // Last point to stop without changing anything: the resets below remove the unpublished generation.
        cancellationToken?.ThrowIfCancellationRequested();

        // Clear statistics cache so listing displays updated data after rebuild
        cacheAccessor.Remove(CACHEKEY_STATISTICS);

        var rebuildId = BeginRebuild(luceneIndex);

        var contentQueryExecutionOptions = new ContentQueryExecutionOptions
        {
            IncludeSecuredItems = luceneSearchOptions.IncludeSecuredItems
        };

        var indexedItems = new List<IIndexEventItemModel>();
        foreach (var channelConfiguration in luceneIndex.ChannelConfigurations)
        {
            foreach (var path in channelConfiguration.IncludedPaths)
            {
                var pathMatch =
                    LucenePathHelper.EndsWithWildcard(path.AliasPath)
                        ? PathMatch.Children(path.AliasPath[..^2])
                        : PathMatch.Single(path.AliasPath);

                foreach (string language in luceneIndex.LanguageNames)
                {
                    if (path.ContentTypes != null && path.ContentTypes.Count > 0)
                    {
                        var queryBuilder = new ContentItemQueryBuilder();

                        foreach (var contentType in path.ContentTypes)
                        {
                            queryBuilder.ForContentType(contentType.ContentTypeName,
                                config => config.ForWebsite(channelConfiguration.WebsiteChannelName, includeUrlPath: true, pathMatch: pathMatch));
                        }

                        queryBuilder.InLanguage(language, useLanguageFallbacks: luceneIndex.UseLanguageFallbacks);

                        var webpages = await executor.GetWebPageResult(queryBuilder,
                            container => container,
                            options: contentQueryExecutionOptions,
                            cancellationToken: cancellationToken ?? default);

                        foreach (var page in webpages)
                        {
                            var item = await MapToEventItem(page, channelConfiguration.WebsiteChannelName);
                            indexedItems.Add(item);
                        }
                    }
                }
            }
        }

        foreach (string language in luceneIndex.LanguageNames)
        {
            if (luceneIndex.IncludedReusableContentTypes != null && luceneIndex.IncludedReusableContentTypes.Count > 0)
            {
                var queryBuilder = new ContentItemQueryBuilder();

                foreach (string reusableContentType in luceneIndex.IncludedReusableContentTypes)
                {
                    queryBuilder.ForContentType(reusableContentType);
                }

                queryBuilder.InLanguage(language, useLanguageFallbacks: luceneIndex.UseLanguageFallbacks);

                var reusableItems = await executor.GetResult(queryBuilder,
                    result => result,
                    options: contentQueryExecutionOptions,
                    cancellationToken: cancellationToken ?? default);

                foreach (var reusableItem in reusableItems)
                {
                    var item = await MapToEventReusableItem(reusableItem);
                    indexedItems.Add(item);
                }
            }
        }

        QueueRebuild(luceneIndex, rebuildId, indexedItems);
    }


    /// <summary>
    /// Starts a rebuild: resets the index on every server that keeps its own copy, and records the new
    /// rebuild's id in the index's storage folder. Any older rebuild still in the queue stops when it sees the
    /// new id.
    /// </summary>
    internal Guid BeginRebuild(LuceneIndex luceneIndex)
    {
        // Newer than the last rebuild, even one from a server whose clock is ahead, so this request is not ignored.
        var rebuildId = LuceneRebuildIdFile.NewIdAfter(TryReadRebuildId(luceneIndex));

        if (!StorageHelper.IsSharedStorage(luceneIndex.StorageContext.IndexStoragePathRoot))
        {
            webFarmService.CreateTask(new ResetIndexWebFarmTask
            {
                IndexName = luceneIndex.IndexName,
                CreatorName = webFarmService.ServerName,
                RebuildId = rebuildId
            });
        }

        IndexWriteGate.Run(luceneIndex, () =>
        {
            // Drop cached searchers before the reset and wait for them to close: the reset moves the older
            // generations to .trash, and that rename fails while a cached reader holds handles inside a folder.
            // The newest published generation stays and keeps serving searches.
            if (!searchCacheInvalidator.InvalidateAndWaitForRelease(luceneIndex))
            {
                log.LogWarning(
                    "Kentico.Xperience.Lucene",
                    $"{nameof(DefaultLuceneClient)}.{nameof(BeginRebuild)}",
                    $"A search over index [{luceneIndex.IndexName}] was still in flight when the rebuild started; its folders may still be locked."
                );
            }

            string root = luceneIndex.StorageContext.IndexStoragePathRoot;

            // A reset of a newer rebuild from another server may have run while this thread waited for the gate.
            // Every server keeps the newer rebuild, so this one is not started here either.
            if (LuceneRebuildIdFile.Read(root) is { } current && LuceneRebuildIdFile.IsNewer(current, rebuildId))
            {
                log.LogInformation("Kentico.Xperience.Lucene", "INDEX_REBUILD_SUPERSEDED",
                    $"Rebuild {rebuildId} of index [{luceneIndex.IndexName}] was not started: the newer rebuild {current} already started.");
                return;
            }

            // The id first: a rebuild that checks it from now on stops, before the reset replaces its generation.
            LuceneRebuildIdFile.Write(root, rebuildId);
            LuceneRebuildAbandonment.Clear(root);
            ResetOrAbandon(luceneIndex, rebuildId);
        });

        return rebuildId;
    }


    /// <summary>
    /// Queues the items of a rebuild, followed by the end-of-rebuild marker that publishes the new generation.
    /// The marker is queued even when there are no items, so an empty index is published.
    /// </summary>
    internal void QueueRebuild(LuceneIndex luceneIndex, Guid rebuildId, IReadOnlyCollection<IIndexEventItemModel> items)
    {
        log.LogInformation(
            "Kentico.Xperience.Lucene",
            "INDEX_REBUILD",
            $"Rebuilding index [{luceneIndex.IndexName}] (rebuild {rebuildId}). {items.Count} items queued for re-indexing. Search serves the previously published index until the rebuild is published."
        );

        foreach (var item in items)
        {
            EnqueueItem(new LuceneQueueItem(item, LuceneTaskType.PUBLISH_INDEX, luceneIndex.IndexName) { RebuildId = rebuildId });
        }

        EnqueueItem(new LuceneQueueItem(null!, LuceneTaskType.PUBLISH_INDEX, luceneIndex.IndexName)
        {
            RebuildId = rebuildId,
            RebuildItemCount = items.Count
        });
    }


    /// <summary>
    /// Adds an item to the indexing queue. Replaceable in tests.
    /// </summary>
    internal Action<LuceneQueueItem> EnqueueItem { get; set; } = LuceneQueueWorker.EnqueueLuceneQueueItem;

    private async Task<IndexEventWebPageItemModel> MapToEventItem(IWebPageContentQueryDataContainer content, string websiteChannelName)
    {
        var languages = await GetAllLanguages();

        string languageName = languages.FirstOrDefault(l => l.ContentLanguageID == content.ContentItemCommonDataContentLanguageID)?.ContentLanguageName ?? string.Empty;

        var item = new IndexEventWebPageItemModel(
            content.WebPageItemID,
            content.WebPageItemGUID,
            languageName,
            content.ContentTypeName,
            content.WebPageItemName,
            content.ContentItemIsSecured,
            content.ContentItemContentTypeID,
            content.ContentItemCommonDataContentLanguageID,
            websiteChannelName,
            content.WebPageItemTreePath,
            content.WebPageItemOrder);

        return item;
    }

    private async Task<IndexEventReusableItemModel> MapToEventReusableItem(IContentQueryDataContainer content)
    {
        var languages = await GetAllLanguages();

        string languageName = languages.FirstOrDefault(l => l.ContentLanguageID == content.ContentItemCommonDataContentLanguageID)?.ContentLanguageName ?? string.Empty;

        var item = new IndexEventReusableItemModel(
            content.ContentItemID,
            content.ContentItemGUID,
            languageName,
            content.ContentTypeName,
            content.ContentItemName,
            content.ContentItemIsSecured,
            content.ContentItemContentTypeID,
            content.ContentItemCommonDataContentLanguageID);

        return item;
    }

    private Task<int> UpsertRecordsInternal(IEnumerable<Document> documents, string indexName)
    {
        var index = indexManager.GetIndex(indexName);
        if (index == null)
        {
            return Task.FromResult(0);
        }

        var scope = LuceneWriteScope.For(index.IndexName);
        var target = scope?.Target ?? LuceneWriteTarget.Live;
        int result = UpsertDocuments(index, documents, target, scope?.RebuildId);

        // Direct calls are not batched by the task processor, so make the change visible right away. A rebuild
        // write changes only the unpublished generation, which no search reads.
        if (target != LuceneWriteTarget.Rebuild)
        {
            searchCacheInvalidator.Invalidate(index);
        }

        return Task.FromResult(result);
    }


    /// <summary>
    /// Replaces the documents (matched by item GUID and language) in the generations that
    /// <paramref name="target"/> names. Does not invalidate the cached searcher; the task processor does that
    /// once per run.
    /// </summary>
    internal int UpsertDocuments(LuceneIndex index, IEnumerable<Document> documents, LuceneWriteTarget target, Guid? rebuildId = null)
    {
        // Enumerated once per generation written.
        var documentList = documents.ToList();
        if (documentList.Count == 0)
        {
            return 0;
        }

        global::Lucene.Net.Facet.FacetsConfig? facetsConfig;
        try
        {
            facetsConfig = serviceProvider.GetRequiredStrategy(index).FacetsConfigFactory();
        }
        catch when (target == LuceneWriteTarget.Live)
        {
            // The change reaches no generation, so the rebuild in progress must not be published without it.
            IndexWriteGate.Run(index, () => AbandonRebuild(index));
            throw;
        }

        // indexing facet requires separate index for toxonomy
        if (facetsConfig is { } facets)
        {
            return WriteToTargets(index, target, rebuildId, storage => luceneIndexService.UseIndexAndTaxonomyWriter(index, (writer, taxonomyWriter) =>
            {
                int count = 0;
                foreach (var document in documentList)
                {
                    DeleteExisting(writer, document);

                    writer.AddDocument(facets.Build(taxonomyWriter, document));
                    count++;

                    if (count % TAXONOMY_COMMIT_INTERVAL == 0)
                    {
                        taxonomyWriter.Commit();
                    }
                }
                taxonomyWriter.Commit();

                return count;
            }, storage));
        }

        // no facets, only index writer opened
        return WriteToTargets(index, target, rebuildId, storage => luceneIndexService.UseWriter(index, writer =>
        {
            int count = 0;
            foreach (var document in documentList)
            {
                DeleteExisting(writer, document);

                writer.AddDocument(document);
                count++;
            }
            return count;
        }, storage));
    }


    /// <summary>
    /// Deletes the indexed copy of the document's item and language: Lucene has no upsert.
    /// </summary>
    private static void DeleteExisting(IndexWriter writer, Document document)
    {
        string? id = document.Get(nameof(IIndexEventItemModel.ItemGuid));
        string? language = document.Get(nameof(IIndexEventItemModel.LanguageName));
        if (id is not null && language is not null)
        {
            writer.DeleteDocuments(new BooleanQuery
            {
                { new TermQuery(new Term(nameof(IIndexEventItemModel.ItemGuid), id)), Occur.MUST },
                { new TermQuery(new Term(nameof(IIndexEventItemModel.LanguageName), language)), Occur.MUST }
            });
        }
    }

    private async Task EnsureIndexLanguagesExist(LuceneIndex luceneIndex)
    {
        var languages = await GetAllLanguages();
        var existingNames = new HashSet<string>(languages.Select(l => l.ContentLanguageName), StringComparer.OrdinalIgnoreCase);

        var unknownNames = luceneIndex.LanguageNames
            .Where(name => !existingNames.Contains(name))
            .ToList();

        if (unknownNames.Count > 0)
        {
            throw new InvalidOperationException(
                $"Index [{luceneIndex.IndexName}] can't be rebuilt. These languages don't exist: {string.Join(", ", unknownNames.Select(n => $"'{n}'"))}. " +
                "Use content language code names (for example 'en', not the culture code 'en-US'). The index was not changed.");
        }
    }

    private Task<IEnumerable<ContentLanguageInfo>> GetAllLanguages() =>
        cache.LoadAsync(async cs =>
        {
            var results = await languageProvider.Get()
                .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

            cs.GetCacheDependency = () => CacheHelper.GetCacheDependency($"{ContentLanguageInfo.OBJECT_TYPE}|all");

            return results;
        }, new CacheSettings(5, nameof(DefaultLuceneClient), nameof(GetAllLanguages)));


    /// <summary>
    /// Gets the last write time of the directory, if the directory itself doesn't have a valid last write time,
    /// it will return the latest last write time of the files within the directory.
    /// If there are no files or an error occurs, it returns DateTime.MinValue.
    /// </summary>
    private static DateTime GetLastWriteTime(CmsDirectoryInfo dir)
    {
        try
        {
            var lastWriteTime = dir.LastWriteTime;
            if (lastWriteTime != DateTime.MinValue)
            {
                return lastWriteTime;
            }

            var files = dir.GetFiles("*", CMS.IO.SearchOption.AllDirectories);
            if (files.Length == 0)
            {
                return DateTime.MinValue;
            }

            return files.Max(f => f.LastWriteTime);
        }
        catch
        {
            return DateTime.MinValue;
        }
    }
}
