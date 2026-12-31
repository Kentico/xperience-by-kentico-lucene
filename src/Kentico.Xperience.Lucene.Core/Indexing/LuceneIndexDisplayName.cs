namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Plain-text names the admin UI shows for an index. An index without a display name shows its code name with
/// an indicator, so the fallback is visible. The stored display name stays empty.
/// </summary>
internal static class LuceneIndexDisplayName
{
    /// <summary>
    /// Shown instead of a display name where the code name is shown next to it, such as the index listing.
    /// </summary>
    public const string NOT_SET = "Not set";


    /// <summary>
    /// Appended to the code name of an index without a display name.
    /// </summary>
    public const string NOT_SET_SUFFIX = " (no display name)";


    /// <summary>
    /// Returns <paramref name="displayName"/>, or <paramref name="indexName"/> with <see cref="NOT_SET_SUFFIX"/> when no
    /// display name is set. For places that show only text, such as breadcrumbs and navigation.
    /// </summary>
    public static string ForText(string? displayName, string indexName) =>
        string.IsNullOrWhiteSpace(displayName) ? indexName + NOT_SET_SUFFIX : displayName.Trim();
}
