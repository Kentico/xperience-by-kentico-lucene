using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Core.Scaling;

internal class LuceneQueueItemDto<TIndexEventItemModel> where TIndexEventItemModel : class, IIndexEventItemModel, new()
{
    public TIndexEventItemModel ItemToIndex { get; set; } = new();

    public LuceneTaskType TaskType { get; set; }

    public string IndexName { get; set; } = string.Empty;

    /// <summary>
    /// The id of the rebuild that queued the item; <see langword="null"/> when it is not part of a rebuild.
    /// </summary>
    public Guid? RebuildId { get; set; }
}


/// <summary>
/// Replays an end-of-rebuild marker (a <see cref="LuceneTaskType.PUBLISH_INDEX"/> item without an item to
/// index) to another server.
/// </summary>
internal class LuceneRebuildEndDto
{
    public string IndexName { get; set; } = string.Empty;

    public Guid? RebuildId { get; set; }

    public int RebuildItemCount { get; set; }
}
