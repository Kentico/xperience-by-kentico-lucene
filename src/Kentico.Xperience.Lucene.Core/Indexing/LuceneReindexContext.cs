namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Describes the index for which <see cref="ILuceneIndexingStrategy.FindItemsToReindex(IndexEventWebPageItemModel, LuceneReindexContext, CancellationToken)"/>
/// or <see cref="ILuceneIndexingStrategy.FindItemsToReindex(IndexEventReusableItemModel, LuceneReindexContext, CancellationToken)"/> is called.
/// </summary>
/// <remarks>
/// One strategy can serve several indexes, so the strategy is called once per index. This type may gain optional properties in future versions.
/// </remarks>
public sealed class LuceneReindexContext
{
    /// <summary>
    /// The code name of the Lucene index the related items are being found for.
    /// </summary>
    public required string IndexName { get; init; }
}
