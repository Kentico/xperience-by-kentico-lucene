using System.Text;

using CMS.Base;
using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.DataEngine.CollectionExtensions;

namespace Kentico.Xperience.Lucene.Core.Indexing;

internal class DefaultLuceneConfigurationStorageService : ILuceneConfigurationStorageService
{
    private readonly IInfoProvider<LuceneIndexItemInfo> indexProvider;


    private readonly IInfoProvider<LuceneIncludedPathItemInfo> pathProvider;


    private readonly IInfoProvider<LuceneContentTypeItemInfo> contentTypeProvider;


    private readonly IInfoProvider<LuceneReusableContentTypeItemInfo> reusableContentTypeProvider;


    private readonly IInfoProvider<LuceneIndexLanguageItemInfo> languageProvider;


    private readonly IInfoProvider<ChannelInfo> channelProvider;


    public DefaultLuceneConfigurationStorageService(
        IInfoProvider<LuceneIndexItemInfo> indexProvider,
        IInfoProvider<LuceneIncludedPathItemInfo> pathProvider,
        IInfoProvider<LuceneContentTypeItemInfo> contentTypeProvider,
        IInfoProvider<LuceneReusableContentTypeItemInfo> reusableContentTypeProvider,
        IInfoProvider<LuceneIndexLanguageItemInfo> languageProvider,
        IInfoProvider<ChannelInfo> channelProvider
    )
    {
        this.indexProvider = indexProvider;
        this.pathProvider = pathProvider;
        this.contentTypeProvider = contentTypeProvider;
        this.languageProvider = languageProvider;
        this.reusableContentTypeProvider = reusableContentTypeProvider;
        this.channelProvider = channelProvider;
    }


    /// <inheritdoc />
    public bool TryCreateIndex(LuceneIndexModel configuration)
    {
        var existingIndex = indexProvider.Get(configuration.IndexName);

        if (existingIndex is not null)
        {
            return false;
        }

        var newInfo = new LuceneIndexItemInfo()
        {
            LuceneIndexItemIndexName = configuration.IndexName ?? string.Empty,
            LuceneIndexItemStrategyName = configuration.StrategyName ?? string.Empty,
            LuceneIndexItemAnalyzerName = configuration.AnalyzerName ?? string.Empty,
            LuceneIndexItemUseLanguageFallbacks = configuration.UseLanguageFallbacks,
            LuceneIndexItemRebuildHook = configuration.RebuildHook ?? string.Empty
        };

        indexProvider.Set(newInfo);

        configuration.Id = newInfo.LuceneIndexItemId;

        if (configuration.LanguageNames is not null)
        {
            foreach (string? language in configuration.LanguageNames)
            {
                var languageInfo = new LuceneIndexLanguageItemInfo()
                {
                    LuceneIndexLanguageItemName = language,
                    LuceneIndexLanguageItemIndexItemId = newInfo.LuceneIndexItemId
                };

                languageInfo.Insert();
            }
        }

        if (configuration.Channels is not null)
        {
            foreach (var channel in configuration.Channels)
            {
                foreach (var path in channel.IncludedPaths)
                {
                    var pathInfo = new LuceneIncludedPathItemInfo()
                    {
                        LuceneIncludedPathItemChannelName = channel.WebsiteChannelName,
                        LuceneIncludedPathItemAliasPath = path.AliasPath,
                        LuceneIncludedPathItemIndexItemId = newInfo.LuceneIndexItemId
                    };
                    pathProvider.Set(pathInfo);

                    if (path.ContentTypes is not null)
                    {
                        foreach (var contentType in path.ContentTypes)
                        {
                            var contentInfo = new LuceneContentTypeItemInfo()
                            {
                                LuceneContentTypeItemContentTypeName = contentType.ContentTypeName,
                                LuceneContentTypeItemIncludedPathItemId = pathInfo.LuceneIncludedPathItemId,
                                LuceneContentTypeItemIndexItemId = newInfo.LuceneIndexItemId
                            };
                            contentInfo.Insert();
                        }
                    }
                }
            }
        }

        if (configuration.ReusableContentTypeNames is not null)
        {
            foreach (string? reusableContentTypeName in configuration.ReusableContentTypeNames)
            {
                var reusableContentTypeItemInfo = new LuceneReusableContentTypeItemInfo()
                {
                    LuceneReusableContentTypeItemContentTypeName = reusableContentTypeName,
                    LuceneReusableContentTypeItemIndexItemId = newInfo.LuceneIndexItemId
                };

                reusableContentTypeItemInfo.Insert();
            }
        }

        return true;
    }


    /// <inheritdoc />
    public async Task<LuceneIndexModel?> GetIndexDataOrNullAsync(int indexId)
    {
        var indexInfo = await indexProvider.GetAsync(indexId, CancellationToken.None);
        if (indexInfo == default)
        {
            return default;
        }

        var paths = await pathProvider.Get()
            .WhereEquals(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var webPageContentTypes = await GetLuceneWebPageContentTypesAsync();

        var languages = await languageProvider.Get()
            .WhereEquals(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var reusableContentTypes = await reusableContentTypeProvider.Get()
            .WhereEquals(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var channelInfos = await GetChannelInfos();

        return new LuceneIndexModel(indexInfo, languages, paths, webPageContentTypes, reusableContentTypes, channelInfos);
    }


    /// <inheritdoc />
    public async Task<LuceneIndexModel?> GetIndexDataOrNullAsync(string indexName)
    {
        var indexInfo = await indexProvider.GetAsync(indexName, CancellationToken.None);
        if (indexInfo == default)
        {
            return default;
        }

        var paths = await pathProvider.Get()
            .WhereEquals(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var webPageContentTypes = await GetLuceneWebPageContentTypesAsync();

        var languages = await languageProvider.Get()
            .WhereEquals(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var reusableContentTypes = await reusableContentTypeProvider.Get()
            .WhereEquals(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId), indexInfo.LuceneIndexItemId)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        var channelInfos = await GetChannelInfos();

        return new LuceneIndexModel(indexInfo, languages, paths, webPageContentTypes, reusableContentTypes, channelInfos);
    }


    /// <inheritdoc />
    public List<string> GetExistingIndexNames() => indexProvider.Get().Select(x => x.LuceneIndexItemIndexName).ToList();


    /// <inheritdoc />
    public List<int> GetIndexIds() => indexProvider.Get().Select(x => x.LuceneIndexItemId).ToList();


    /// <inheritdoc />
    public async Task<IEnumerable<LuceneIndexModel>> GetAllIndexDataAsync()
    {
        var indexInfos = (await indexProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None)).ToList();
        if (indexInfos.Count == 0)
        {
            return [];
        }

        var paths = (await pathProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None)).ToList();

        var webPageContentTypes = await GetLuceneWebPageContentTypesAsync();

        var languages = (await languageProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None)).ToList();

        var reusableContentTypes = (await reusableContentTypeProvider.Get().GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None)).ToList();

        var channelInfos = await GetChannelInfos();

        return indexInfos.Select(index => new LuceneIndexModel(index, languages, paths, webPageContentTypes, reusableContentTypes, channelInfos));
    }


    /// <inheritdoc />
    public async Task<bool> TryEditIndexAsync(LuceneIndexModel configuration)
    {
        configuration.IndexName = RemoveWhitespacesUsingStringBuilder(configuration.IndexName ?? string.Empty);

        var indexInfo = await indexProvider.GetAsync(configuration.Id, CancellationToken.None);

        if (indexInfo is null)
        {
            return false;
        }

        indexInfo.LuceneIndexItemRebuildHook = configuration.RebuildHook ?? string.Empty;
        indexInfo.LuceneIndexItemStrategyName = configuration.StrategyName ?? string.Empty;
        indexInfo.LuceneIndexItemAnalyzerName = configuration.AnalyzerName ?? string.Empty;
        indexInfo.LuceneIndexItemIndexName = configuration.IndexName ?? string.Empty;
        indexInfo.LuceneIndexItemUseLanguageFallbacks = configuration.UseLanguageFallbacks;

        await indexProvider.SetAsync(indexInfo, CancellationToken.None);

        RemoveUnusedIndexLanguages(configuration);
        await SetNewIndexLanguagesAsync(configuration, indexInfo);

        RemoveUnusedReusableContentTypes(configuration);
        await SetNewIndexReusableContentTypeItemsAsync(configuration, indexInfo);

        await RemoveUnusedIndexPathsAsync(configuration);

        var existingPathIds = GetExistingIndexPathIds(configuration);
        var existingPaths = await GetExistingIndexPathsAsync(configuration);

        SetNewIndexPaths(configuration, existingPathIds, indexInfo);
        UpdateEditedIndexPaths(configuration, existingPaths);

        var existingContentTypes = await GetExistingIndexContentTypesAsync(configuration);
        RemoveUnusedIndexContentTypesFromEditedPaths(existingContentTypes, configuration);
        SetNewIndexContentTypes(configuration, indexInfo, existingPaths, existingContentTypes);

        return true;
    }


    /// <inheritdoc />
    public bool TryDeleteIndex(int id)
    {
        indexProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIndexItemInfo.LuceneIndexItemId)} = {id}"));
        pathProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId)} = {id}"));
        languageProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId)} = {id}"));
        contentTypeProvider.BulkDelete(new WhereCondition($"{nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIndexItemId)} = {id}"));
        reusableContentTypeProvider.BulkDelete(new WhereCondition($"{nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId)} = {id}"));

        return true;
    }


    /// <inheritdoc />
    public bool TryDeleteIndex(LuceneIndexModel configuration)
    {
        indexProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIndexItemInfo.LuceneIndexItemId)} = {configuration.Id}"));
        pathProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId)} = {configuration.Id}"));
        languageProvider.BulkDelete(new WhereCondition($"{nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId)} = {configuration.Id}"));
        contentTypeProvider.BulkDelete(new WhereCondition($"{nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIndexItemId)} = {configuration.Id}"));
        reusableContentTypeProvider.BulkDelete(new WhereCondition($"{nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId)} = {configuration.Id}"));

        return true;
    }


    private async Task<IEnumerable<LuceneIndexContentType>> GetLuceneWebPageContentTypesAsync()
        => await contentTypeProvider
            .Get().Source(x =>
                x.InnerJoin<DataClassInfo>(
                    nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemContentTypeName),
                    nameof(DataClassInfo.ClassName))
            )
            .Columns(nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemContentTypeName),
            nameof(DataClassInfo.ClassDisplayName),
            nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIncludedPathItemId))
            .GetEnumerableTypedResultAsync(x =>
            {
                var dataContainer = new DataRecordContainer(x);
                return new LuceneIndexContentType(
                    (string)dataContainer[nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemContentTypeName)],
                    (string)dataContainer[nameof(DataClassInfo.ClassDisplayName)],
                    (int)dataContainer[nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIncludedPathItemId)]);
            }, cancellationToken: CancellationToken.None);


    private void RemoveUnusedIndexLanguages(LuceneIndexModel configuration)
    {
        var removeLanguagesQuery = languageProvider
           .Get()
           .WhereEquals(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId), configuration.Id)
           .WhereNotIn(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemName), configuration.LanguageNames.ToArray());

        languageProvider.BulkDelete(new WhereCondition(removeLanguagesQuery));
    }


    private void RemoveUnusedReusableContentTypes(LuceneIndexModel configuration)
    {
        var removeReusableContentTypesQuery = reusableContentTypeProvider
            .Get()
            .WhereEquals(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId), configuration.Id)
            .WhereNotIn(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemContentTypeName), configuration.ReusableContentTypeNames.ToArray());

        reusableContentTypeProvider.BulkDelete(new WhereCondition(removeReusableContentTypesQuery));
    }


    private async Task<IEnumerable<string>> GetNewLanguagesOnIndexAsync(LuceneIndexModel configuration)
    {
        var existingLanguages = await languageProvider
             .Get()
             .WhereEquals(nameof(LuceneIndexLanguageItemInfo.LuceneIndexLanguageItemIndexItemId), configuration.Id)
             .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        return configuration.LanguageNames.Where(x => !existingLanguages.Any(y => y.LuceneIndexLanguageItemName == x));
    }


    private async Task<IEnumerable<string>> GetNewReusableContentTypesOnIndexAsync(LuceneIndexModel configuration)
    {
        var existingReusableContentTypes = await reusableContentTypeProvider
            .Get()
            .WhereEquals(nameof(LuceneReusableContentTypeItemInfo.LuceneReusableContentTypeItemIndexItemId), configuration.Id)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        return configuration.ReusableContentTypeNames.Where(x => !existingReusableContentTypes.Any(y => y.LuceneReusableContentTypeItemContentTypeName == x));
    }


    private async Task SetNewIndexLanguagesAsync(LuceneIndexModel configuration, LuceneIndexItemInfo indexInfo)
    {
        var newLanguages = await GetNewLanguagesOnIndexAsync(configuration);

        foreach (string? language in newLanguages)
        {
            var languageInfo = new LuceneIndexLanguageItemInfo()
            {
                LuceneIndexLanguageItemName = language,
                LuceneIndexLanguageItemIndexItemId = indexInfo.LuceneIndexItemId,
            };

            await languageProvider.SetAsync(languageInfo, CancellationToken.None);
        }
    }


    private async Task SetNewIndexReusableContentTypeItemsAsync(LuceneIndexModel configuration, LuceneIndexItemInfo indexInfo)
    {
        var newReusableContentTypes = await GetNewReusableContentTypesOnIndexAsync(configuration);

        foreach (string? reusableContentType in newReusableContentTypes)
        {
            var reusableContentTypeInfo = new LuceneReusableContentTypeItemInfo()
            {
                LuceneReusableContentTypeItemContentTypeName = reusableContentType,
                LuceneReusableContentTypeItemIndexItemId = indexInfo.LuceneIndexItemId,
            };

            await reusableContentTypeProvider.SetAsync(reusableContentTypeInfo, CancellationToken.None);
        }
    }


    private async Task RemoveUnusedIndexPathsAsync(LuceneIndexModel configuration)
    {
        var removePathsQuery = pathProvider
            .Get()
            .WhereEquals(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId), configuration.Id)
            .WhereNotIn(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemId), configuration.Channels.GetIdsOfAllIncludedPaths());

        var removedPaths = await removePathsQuery.GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);

        pathProvider.BulkDelete(removePathsQuery);

        RemoveUnusedIndexContentTypes(removedPaths);
    }


    private HashSet<int> GetExistingIndexPathIds(LuceneIndexModel configuration)
        => pathProvider
            .Get()
            .WhereEquals(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId), configuration.Id)
            .Select(x => x.LuceneIncludedPathItemId)
            .ToHashSetCollection();


    private async Task<IEnumerable<LuceneIncludedPathItemInfo>> GetExistingIndexPathsAsync(LuceneIndexModel configuration)
        => await pathProvider
            .Get()
            .WhereEquals(nameof(LuceneIncludedPathItemInfo.LuceneIncludedPathItemIndexItemId), configuration.Id)
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);


    private void SetNewIndexPaths(LuceneIndexModel configuration, HashSet<int> existingPathIds, LuceneIndexItemInfo indexInfo)
    {
        foreach (var channel in configuration.Channels)
        {
            var newPaths = channel.IncludedPaths.ExceptBy(existingPathIds, path => path.Identifier ?? 0);

            foreach (var path in newPaths)
            {
                var pathInfo = new LuceneIncludedPathItemInfo()
                {
                    LuceneIncludedPathItemAliasPath = path.AliasPath,
                    LuceneIncludedPathItemIndexItemId = indexInfo.LuceneIndexItemId,
                    LuceneIncludedPathItemChannelName = channel.WebsiteChannelName
                };
                pathProvider.Set(pathInfo);

                if (path.ContentTypes != null)
                {
                    foreach (var contentType in path.ContentTypes)
                    {
                        var contentInfo = new LuceneContentTypeItemInfo()
                        {
                            LuceneContentTypeItemContentTypeName = contentType.ContentTypeName ?? string.Empty,
                            LuceneContentTypeItemIncludedPathItemId = pathInfo.LuceneIncludedPathItemId,
                            LuceneContentTypeItemIndexItemId = indexInfo.LuceneIndexItemId,
                        };
                        contentInfo.Insert();
                    }
                }
            }
        }
    }


    private void RemoveUnusedIndexContentTypes(IEnumerable<LuceneIncludedPathItemInfo> removedPaths)
    {
        var removeContentTypesQuery = contentTypeProvider
             .Get()
             .WhereIn(nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIncludedPathItemId), removedPaths.Select(x => x.LuceneIncludedPathItemId).ToArray());

        contentTypeProvider.BulkDelete(removeContentTypesQuery);
    }


    private async Task<IEnumerable<LuceneContentTypeItemInfo>> GetExistingIndexContentTypesAsync(LuceneIndexModel configuration)
        => await contentTypeProvider
        .Get()
        .WhereIn(nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemIncludedPathItemId), configuration.Channels.GetIdsOfAllIncludedPaths())
        .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);


    private void RemoveUnusedIndexContentTypesFromEditedPaths(IEnumerable<LuceneContentTypeItemInfo> allExistingContentTypes, LuceneIndexModel configuration)
    {
        int[] removedContentTypeIdsFromEditedPaths = [.. allExistingContentTypes.GetIdsOfExistingContentTypesNotInNewChannelConfigurations(configuration.Channels)];

        contentTypeProvider.BulkDelete(contentTypeProvider.Get().WhereIn(nameof(LuceneContentTypeItemInfo.LuceneContentTypeItemId), removedContentTypeIdsFromEditedPaths));
    }


    private static void UpdateEditedIndexPaths(LuceneIndexModel configuration, IEnumerable<LuceneIncludedPathItemInfo> existingPaths)
    {
        foreach (var path in existingPaths)
        {
            path.LuceneIncludedPathItemAliasPath = configuration.GetAliasPath(path.LuceneIncludedPathItemId);
            path.Update();
        }
    }


    private void SetNewIndexContentTypes(LuceneIndexModel configuration, LuceneIndexItemInfo indexInfo, IEnumerable<LuceneIncludedPathItemInfo> existingPaths, IEnumerable<LuceneContentTypeItemInfo> existingContentTypes)
    {
        foreach (var path in existingPaths)
        {
            foreach (var contentType in configuration.Channels.GetContentTypesOfAPathConfigurationNotInExisting(path, existingContentTypes)
            )
            {
                var contentInfo = new LuceneContentTypeItemInfo()
                {
                    LuceneContentTypeItemContentTypeName = contentType.ContentTypeName ?? string.Empty,
                    LuceneContentTypeItemIncludedPathItemId = path.LuceneIncludedPathItemId,
                    LuceneContentTypeItemIndexItemId = indexInfo.LuceneIndexItemId,
                };
                contentInfo.Insert();
            }
        }
    }


    private static string RemoveWhitespacesUsingStringBuilder(string source)
    {
        var builder = new StringBuilder(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (!char.IsWhiteSpace(c))
            {
                builder.Append(c);
            }
        }
        return source.Length == builder.Length ? source : builder.ToString();
    }

    private Task<IEnumerable<ChannelInfo>> GetChannelInfos()
        => channelProvider.Get()
            .WhereEquals(nameof(ChannelInfo.ChannelType), ChannelType.Website.ToString())
            .GetEnumerableTypedResultAsync(cancellationToken: CancellationToken.None);
}
