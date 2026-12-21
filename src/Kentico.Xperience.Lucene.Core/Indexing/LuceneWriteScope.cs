namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Carries the write target of the task processor through calls to <see cref="ILuceneClient"/>, so that a client that
/// decorates <see cref="DefaultLuceneClient"/> still writes rebuild items to the rebuild's generation only.
/// </summary>
/// <remarks>
/// <see cref="DefaultLuceneClient.UpsertRecords"/> and <see cref="DefaultLuceneClient.DeleteRecords"/> write to
/// <see cref="LuceneWriteTarget.Live"/> outside a scope.
/// </remarks>
internal sealed class LuceneWriteScope : IDisposable
{
    private static readonly AsyncLocal<LuceneWriteScope?> current = new();

    private readonly LuceneWriteScope? previous;


    private LuceneWriteScope(string indexName, LuceneWriteTarget target, Guid? rebuildId)
    {
        IndexName = indexName;
        Target = target;
        RebuildId = rebuildId;
        previous = current.Value;
        current.Value = this;
    }


    /// <summary>
    /// The index the scope applies to. Calls for other indexes write to <see cref="LuceneWriteTarget.Live"/>.
    /// </summary>
    internal string IndexName { get; }

    internal LuceneWriteTarget Target { get; }

    internal Guid? RebuildId { get; }

    /// <summary>
    /// The scope for a write to <paramref name="indexName"/>, or <see langword="null"/> when there is none or the
    /// current scope applies to another index.
    /// </summary>
    internal static LuceneWriteScope? For(string indexName) =>
        current.Value is { } scope && string.Equals(scope.IndexName, indexName, StringComparison.OrdinalIgnoreCase) ? scope : null;


    internal static LuceneWriteScope Begin(string indexName, LuceneWriteTarget target, Guid? rebuildId) => new(indexName, target, rebuildId);


    public void Dispose() => current.Value = previous;
}
