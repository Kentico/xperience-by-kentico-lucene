using System.Collections.Concurrent;

using CmsFile = CMS.IO.File;
using CmsPath = CMS.IO.Path;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Records rebuilds that must not be published because a content change could not be written to them.
/// </summary>
/// <remarks>
/// Kept apart from <see cref="LuceneRebuildIdFile"/>, so abandoning a rebuild does not change which rebuild is the
/// newest. It is recorded in this process first, then in a file next to the rebuild id file: a rebuild stays
/// abandoned in this process even when the file can't be written.
/// </remarks>
internal static class LuceneRebuildAbandonment
{
    internal const string FILE_NAME = "rebuild-abandoned.txt";

    /// <summary>
    /// Per index storage root: the abandoned rebuild id, or <see langword="null"/> when that id could not be read.
    /// Then every rebuild is abandoned until a new rebuild starts in this process (see <see cref="Clear"/>).
    /// </summary>
    private static readonly ConcurrentDictionary<string, Guid?> abandoned = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Abandons rebuild <paramref name="rebuildId"/>, or, when <see langword="null"/> (its id could not be read),
    /// every rebuild until a new one starts.
    /// </summary>
    /// <exception cref="Exception">The file could not be written. The rebuild is still abandoned in this process.</exception>
    internal static void Abandon(string indexStoragePathRoot, Guid? rebuildId)
    {
        // A late abandonment of an older rebuild must not replace that of a newer one, nor the abandonment of every
        // rebuild (null).
        abandoned.AddOrUpdate(
            Key(indexStoragePathRoot),
            rebuildId,
            (_, existing) => existing is null || rebuildId is null ? null : Newer(existing.Value, rebuildId.Value));

        if (rebuildId is not { } fileId)
        {
            return;
        }

        StorageMetadataCache.Clear();
        string path = GetPath(indexStoragePathRoot);
        if (CmsFile.Exists(path)
            && Guid.TryParse(CmsFile.ReadAllText(path).Trim(), out var recorded)
            && LuceneRebuildIdFile.IsNewer(recorded, fileId))
        {
            return;
        }

        CmsFile.WriteAllText(path, fileId.ToString("D"));
    }


    private static Guid Newer(Guid a, Guid b) => LuceneRebuildIdFile.IsNewer(b, a) ? b : a;


    /// <summary>
    /// Abandons rebuild <paramref name="rebuildId"/> after its reset failed. A failure to record it in the file is
    /// ignored, so the reset's exception is the one reported; it is still abandoned in this process.
    /// </summary>
    internal static void AbandonAfterFailedReset(string indexStoragePathRoot, Guid rebuildId)
    {
        try
        {
            Abandon(indexStoragePathRoot, rebuildId);
        }
        catch (Exception)
        {
            // Recorded in this process; the caller rethrows the reset failure.
        }
    }


    /// <summary>
    /// Indicates whether rebuild <paramref name="rebuildId"/> was abandoned. Throws when the file can't be read, so
    /// the rebuild is not published.
    /// </summary>
    internal static bool IsAbandoned(string indexStoragePathRoot, Guid rebuildId)
    {
        if (abandoned.TryGetValue(Key(indexStoragePathRoot), out var entry) && (entry is null || entry == rebuildId))
        {
            return true;
        }

        StorageMetadataCache.Clear();

        string path = GetPath(indexStoragePathRoot);

        return CmsFile.Exists(path)
            && Guid.TryParse(CmsFile.ReadAllText(path).Trim(), out var fileId)
            && fileId == rebuildId;
    }


    /// <summary>
    /// Indicates whether the rebuild in progress was abandoned, for a publish that carries no rebuild id:
    /// <paramref name="currentRebuildId"/> is the id in the rebuild id file, or <see langword="null"/> when there is
    /// none or it could not be read. Then any abandonment recorded in this process counts.
    /// </summary>
    internal static bool IsCurrentAbandoned(string indexStoragePathRoot, Guid? currentRebuildId) =>
        currentRebuildId is { } id
            ? IsAbandoned(indexStoragePathRoot, id)
            : abandoned.ContainsKey(Key(indexStoragePathRoot));


    /// <summary>
    /// Forgets the abandonment recorded in this process. Called when a new rebuild starts: it replaces the abandoned one.
    /// </summary>
    internal static void Clear(string indexStoragePathRoot) => abandoned.TryRemove(Key(indexStoragePathRoot), out _);


    private static string GetPath(string indexStoragePathRoot) =>
        CmsPath.Combine(indexStoragePathRoot, FILE_NAME).Replace('\\', '/');


    private static string Key(string indexStoragePathRoot) => indexStoragePathRoot.Replace('\\', '/').TrimEnd('/');
}
