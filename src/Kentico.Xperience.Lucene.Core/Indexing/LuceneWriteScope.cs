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


    private LuceneWriteScope(LuceneWriteTarget target, Guid? rebuildId)
    {
        Target = target;
        RebuildId = rebuildId;
        previous = current.Value;
        current.Value = this;
    }


    internal LuceneWriteTarget Target { get; }

    internal Guid? RebuildId { get; }

    internal static LuceneWriteScope? Current => current.Value;


    internal static LuceneWriteScope Begin(LuceneWriteTarget target, Guid? rebuildId) => new(target, rebuildId);


    public void Dispose() => current.Value = previous;
}
