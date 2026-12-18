namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Thrown instead of writing items of a rebuild that a newer rebuild has replaced.
/// </summary>
internal sealed class RebuildSupersededException(Guid rebuildId)
    : InvalidOperationException($"Rebuild {rebuildId} was replaced by a newer rebuild.")
{
    internal Guid RebuildId { get; } = rebuildId;
}
