namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// A queued item to be processed by <see cref="LuceneQueueWorker"/> which
/// represents a recent change made to an indexed <see cref="ItemToIndex"/> which is a representation of a <see cref="IIndexEventItemModel"/>.
/// </summary>
public sealed class LuceneQueueItem
{
    /// <summary>
    /// The <see cref="ItemToIndex"/> that was changed.
    /// </summary>
    public IIndexEventItemModel ItemToIndex { get; }

    /// <summary>
    /// The type of the Lucene task.
    /// </summary>
    public LuceneTaskType TaskType { get; }

    /// <summary>
    /// The code name of the Lucene index to be updated.
    /// </summary>
    public string IndexName { get; }

    /// <summary>
    /// The id of the rebuild that queued this item, or <see langword="null"/> for an item that is not part of a
    /// rebuild or was queued by a server that does not send rebuild ids.
    /// </summary>
    internal Guid? RebuildId { get; init; }

    /// <summary>
    /// On the end-of-rebuild marker: the number of items the rebuild queued.
    /// </summary>
    internal int RebuildItemCount { get; init; }

    /// <summary>
    /// Indicates whether this item marks the end of a rebuild: a <see cref="LuceneTaskType.PUBLISH_INDEX"/> item
    /// without an item to index. Only this item publishes the rebuilt generation.
    /// </summary>
    internal bool IsRebuildEnd => TaskType == LuceneTaskType.PUBLISH_INDEX && ItemToIndex is null;

    /// <summary>
    /// Indicates whether this item indexes one item of a rebuild.
    /// </summary>
    internal bool IsRebuildItem => TaskType == LuceneTaskType.PUBLISH_INDEX && ItemToIndex is not null;

    /// <summary>
    /// Initializes a new instance of the <see cref="LuceneQueueItem"/> class.
    /// </summary>
    /// <param name="itemToIndex">The <see cref="IIndexEventItemModel"/> that was changed.</param>
    /// <param name="taskType">The type of the Lucene task.</param>
    /// <param name="indexName">The code name of the Lucene index to be updated.</param>
    /// <exception cref="ArgumentNullException" />
    public LuceneQueueItem(IIndexEventItemModel itemToIndex, LuceneTaskType taskType, string indexName)
    {
        if (string.IsNullOrEmpty(indexName))
        {
            throw new ArgumentNullException(nameof(indexName));
        }
        if (taskType != LuceneTaskType.PUBLISH_INDEX && itemToIndex == null)
        {
            throw new ArgumentNullException(nameof(itemToIndex));
        }

        ItemToIndex = itemToIndex;
        TaskType = taskType;
        IndexName = indexName;
    }
}
