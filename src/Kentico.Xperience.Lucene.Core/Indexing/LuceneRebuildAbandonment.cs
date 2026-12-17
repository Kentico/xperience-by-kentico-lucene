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
    /// The line that abandons every rebuild: written when the id of the abandoned rebuild could not be read.
    /// </summary>
    private const string ALL = "*";

    /// <summary>
    /// Per index storage root: the abandoned rebuild ids, or <see langword="null"/> for every rebuild. Entries are
    /// only added, never replaced, until a new rebuild starts in this process (see <see cref="Clear"/>).
    /// </summary>
    private static readonly ConcurrentDictionary<string, HashSet<Guid>?> abandoned = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Abandons rebuild <paramref name="rebuildId"/>, or, when <see langword="null"/> (its id could not be read),
    /// every rebuild until a new one starts.
    /// </summary>
    /// <exception cref="Exception">The file could not be written. The rebuild is still abandoned in this process.</exception>
    internal static void Abandon(string indexStoragePathRoot, Guid? rebuildId) =>
        // With resets, writes and publishes of the index: no other thread of this process reads or replaces the file
        // between the read and the write below.
        IndexWriteGate.Run(indexStoragePathRoot, () => AbandonInGate(indexStoragePathRoot, rebuildId));


    private static void AbandonInGate(string indexStoragePathRoot, Guid? rebuildId)
    {
        abandoned.AddOrUpdate(
            Key(indexStoragePathRoot),
            _ => rebuildId is { } id ? [id] : null,
            (_, existing) => existing is null || rebuildId is not { } id ? null : [.. existing, id]);

        StorageMetadataCache.Clear();
        string path = GetPath(indexStoragePathRoot);
        string line = rebuildId is { } fileId ? fileId.ToString("D") : ALL;
        string existingText = CmsFile.Exists(path) ? CmsFile.ReadAllText(path) : string.Empty;

        if (!ReadLines(existingText).Contains(line))
        {
            CmsFile.WriteAllText(path, existingText.TrimEnd() + (existingText.Length > 0 ? "\n" : string.Empty) + line);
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
    internal static bool IsAbandoned(string indexStoragePathRoot, Guid rebuildId) =>
        IsAbandonedInProcess(indexStoragePathRoot, rebuildId) || FileAbandons(indexStoragePathRoot, rebuildId.ToString("D"));


    /// <summary>
    /// Indicates whether the rebuild in progress was abandoned, for a publish that carries no rebuild id:
    /// <paramref name="currentRebuildId"/> is the id in the rebuild id file, or <see langword="null"/> when there is
    /// none. Then any abandonment counts.
    /// </summary>
    internal static bool IsCurrentAbandoned(string indexStoragePathRoot, Guid? currentRebuildId)
    {
        if (currentRebuildId is { } id)
        {
            return IsAbandoned(indexStoragePathRoot, id);
        }

        return abandoned.ContainsKey(Key(indexStoragePathRoot)) || FileAbandons(indexStoragePathRoot, null);
    }


    /// <summary>
    /// Forgets every abandonment, in this process and in the file. Called when a new rebuild starts: it replaces the
    /// abandoned ones. When the file can't be deleted it stays: the new rebuild is then not published either, which
    /// is safe, and the next rebuild tries again.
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


    private static bool IsAbandonedInProcess(string indexStoragePathRoot, Guid rebuildId) =>
        abandoned.TryGetValue(Key(indexStoragePathRoot), out var ids) && (ids is null || ids.Contains(rebuildId));


    /// <summary>
    /// Indicates whether the file abandons every rebuild, or the rebuild with id <paramref name="line"/> when given;
    /// with <see langword="null"/>, whether it abandons any rebuild.
    /// </summary>
    private static bool FileAbandons(string indexStoragePathRoot, string? line)
    {
        StorageMetadataCache.Clear();

        string path = GetPath(indexStoragePathRoot);
        if (!CmsFile.Exists(path))
        {
            return false;
        }

        var lines = ReadLines(CmsFile.ReadAllText(path));

        return line is null ? lines.Count > 0 : lines.Contains(ALL) || lines.Contains(line);
    }


    private static HashSet<string> ReadLines(string text) =>
        [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];


    private static string GetPath(string indexStoragePathRoot) =>
        CmsPath.Combine(indexStoragePathRoot, FILE_NAME).Replace('\\', '/');


    private static string Key(string indexStoragePathRoot) => indexStoragePathRoot.Replace('\\', '/').TrimEnd('/');
}
