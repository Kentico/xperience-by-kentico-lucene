using Lucene.Net.Documents;
using Lucene.Net.Facet;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Default indexing strategy that provides simple indexing.
/// </summary>
public class DefaultLuceneIndexingStrategy : ILuceneIndexingStrategy
{
    /// <summary>
    /// Called when indexing a search model. Enables overriding of multiple fields with custom data.
    /// By default, no custom content item fields or secured items are indexed, only the contents of <see cref="IIndexEventItemModel"/> and fields defined in <see cref="BaseDocumentProperties"/>
    /// </summary>
    /// <param name="item">The <see cref="IIndexEventItemModel"/> currently being indexed.</param>
    /// <param name="context">Describes the index the document is created for. Not used by the default implementation.</param>
    /// <param name="cancellationToken">The cancellation token for the task. Not used by the default implementation.</param>
    /// <returns>Modified Lucene document.</returns>
    public virtual Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        if (item.IsSecured)
        {
            return Task.FromResult<Document?>(null);
        }

        var indexDocument = new Document()
        {
            new TextField(nameof(item.Name), item.Name, Field.Store.YES),
        };

        return Task.FromResult<Document?>(indexDocument);
    }

    /// <inheritdoc />
    public virtual FacetsConfig? FacetsConfigFactory() => null;

    /// <inheritdoc />
    public virtual async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) => await Task.FromResult(new List<IIndexEventItemModel>() { changedItem });

    /// <inheritdoc />
    public virtual async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken) => await Task.FromResult(new List<IIndexEventItemModel>() { changedItem });
    public virtual async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem) => await Task.FromResult(new List<IIndexEventItemModel>() { changedItem });

    /// <summary>
    /// Declares the <c>Name</c> text field indexed by <see cref="MapToLuceneDocumentOrNull"/>.
    /// Override to declare the fields of a custom document.
    /// </summary>
    public virtual IEnumerable<LuceneSearchFieldDescriptor> GetSearchFieldDescriptors() =>
        [new(nameof(IIndexEventItemModel.Name), LuceneSearchFieldKind.Text, "Name")];
}

