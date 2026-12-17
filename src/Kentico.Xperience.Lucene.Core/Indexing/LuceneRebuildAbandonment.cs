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
    /// Then every rebuild is abandoned in this process until a new rebuild starts (see <see cref="Clear"/>).
    /// </summary>
    private static readonly ConcurrentDictionary<string, Guid?> abandoned = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Abandons rebuild <paramref name="rebuildId"/>, or, when <see langword="null"/> (its id could not be read),
    /// every rebuild of this process until a new one starts.
    /// </summary>
    /// <exception cref="Exception">The file could not be written. The rebuild is still abandoned in this process.</exception>
    internal static void Abandon(string indexStoragePathRoot, Guid? rebuildId)
    {
        abandoned.AddOrUpdate(Key(indexStoragePathRoot), rebuildId, (_, existing) => existing is null ? null : rebuildId);

        if (rebuildId is { } id)
        {
            CmsFile.WriteAllText(GetPath(indexStoragePathRoot), id.ToString("D"));
        }
    }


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

        return ReadFile(indexStoragePathRoot) == rebuildId;
    }


    /// <summary>
    /// Indicates whether the rebuild in progress was abandoned, for a publish that carries no rebuild id:
    /// <paramref name="currentRebuildId"/> is the id in the rebuild id file, or <see langword="null"/> when there is
    /// none. Then any abandonment counts.
    /// </summary>
    internal static bool IsCurrentAbandoned(string indexStoragePathRoot, Guid? currentRebuildId) =>
        currentRebuildId is { } id
            ? IsAbandoned(indexStoragePathRoot, id)
            : abandoned.ContainsKey(Key(indexStoragePathRoot)) || ReadFile(indexStoragePathRoot) is not null;


    /// <summary>
    /// Forgets the abandonment, in this process and in the file. Called when a new rebuild starts: it replaces the
    /// abandoned one. When the file can't be deleted it stays; it names the old rebuild only, so the new one is
    /// unaffected.
    /// </summary>
    internal static void Clear(string indexStoragePathRoot)
    {
        abandoned.TryRemove(Key(indexStoragePathRoot), out _);

        try
        {
            string path = GetPath(indexStoragePathRoot);
            if (CmsFile.Exists(path))
            {
                CmsFile.Delete(path);
            }
        }
        catch (Exception)
        {
            // See the summary.
        }
    }


    private static Guid? ReadFile(string indexStoragePathRoot)
    {
        // Other threads and servers write the file: do not use metadata cached for this thread.
        StorageMetadataCache.Clear();

        string path = GetPath(indexStoragePathRoot);

        return CmsFile.Exists(path) && Guid.TryParse(CmsFile.ReadAllText(path).Trim(), out var id) ? id : null;
    }


    private static string GetPath(string indexStoragePathRoot) =>
        CmsPath.Combine(indexStoragePathRoot, FILE_NAME).Replace('\\', '/');


    private static string Key(string indexStoragePathRoot) => indexStoragePathRoot.Replace('\\', '/').TrimEnd('/');
}
