namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Describes the index for which <see cref="ILuceneIndexingStrategy.MapToLuceneDocumentOrNull(IIndexEventItemModel, LuceneDocumentMappingContext, CancellationToken)"/> is called.
/// </summary>
/// <remarks>
/// One strategy can serve several indexes, so the same item can be mapped once per index. This type may gain optional properties in future versions.
/// </remarks>
public sealed class LuceneDocumentMappingContext
{
    /// <summary>
    /// The code name of the Lucene index the document is being created for.
    /// </summary>
    public required string IndexName { get; init; }
}
