using CMS.ContentEngine.Internal;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Lucene extension methods for the <see cref="IIndexEventItemModel"/> class.
/// </summary>
internal static class IndexedItemModelExtensions
{
    /// <summary>
    /// Returns true if the index's channels, languages, included paths and content types include the web page item.
    /// </summary>
    /// <param name="item">The web page item to check.</param>
    /// <param name="luceneIndex">The index whose configuration is checked.</param>
    /// <exception cref="ArgumentNullException" />
    public static bool IsIndexedByIndex(this IndexEventWebPageItemModel item, LuceneIndex luceneIndex)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(luceneIndex);

        if (!luceneIndex.ChannelConfigurations.Any(x => string.Equals(item.WebsiteChannelName, x.WebsiteChannelName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!luceneIndex.LanguageNames.Exists(x => string.Equals(x, item.LanguageName, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        return luceneIndex.ChannelConfigurations.Any(channel => channel.IncludedPaths.Any(path =>
        {
            bool matchesContentType = path.ContentTypes.Exists(x => string.Equals(x.ContentTypeName, item.ContentTypeName, StringComparison.OrdinalIgnoreCase));
            bool matchesChannel = string.Equals(channel.WebsiteChannelName, item.WebsiteChannelName, StringComparison.OrdinalIgnoreCase);

            if (!matchesContentType || !matchesChannel)
            {
                return false;
            }

            // Supports wildcard matching
            if (LucenePathHelper.EndsWithWildcard(path.AliasPath))
            {
                string pathToMatch = path.AliasPath[..^2];
                var pathsOnPath = TreePathUtils.GetTreePathsOnPath(item.WebPageItemTreePath, true, false).ToHashSet();

                return pathsOnPath.Any(p => p.StartsWith(pathToMatch, StringComparison.OrdinalIgnoreCase));
            }

            return item.WebPageItemTreePath.Equals(path.AliasPath, StringComparison.OrdinalIgnoreCase);
        }));
    }

    /// <summary>
    /// Returns true if the index's reusable content types and languages include the reusable item.
    /// </summary>
    /// <param name="item">The reusable item to check.</param>
    /// <param name="luceneIndex">The index whose configuration is checked.</param>
    /// <exception cref="ArgumentNullException" />
    public static bool IsIndexedByIndex(this IndexEventReusableItemModel item, LuceneIndex luceneIndex)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(luceneIndex);

        bool matchesContentType = luceneIndex.IncludedReusableContentTypes.Exists(x => string.Equals(x, item.ContentTypeName, StringComparison.OrdinalIgnoreCase));

        if (!matchesContentType)
        {
            return false;
        }

        if (luceneIndex.LanguageNames.Exists(x => string.Equals(x, item.LanguageName, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }
}
