namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Names the index generations a write goes to.
/// </summary>
internal enum LuceneWriteTarget
{
    /// <summary>
    /// Content events and direct calls: the published generation, and also the unpublished generation of a
    /// rebuild in progress, so the change survives its publish. When nothing is published yet, the newest
    /// generation.
    /// </summary>
    Live,

    /// <summary>
    /// Items of a rebuild that has an id: the unpublished generation only.
    /// </summary>
    Rebuild,

    /// <summary>
    /// Items of a rebuild without an id (queued by a server that does not send rebuild ids): the newest
    /// generation, published or not, as before rebuild ids existed.
    /// </summary>
    LegacyRebuild,
}
