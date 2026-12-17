using CMS.Core;

using CmsDirectory = CMS.IO.Directory;
using CmsFile = CMS.IO.File;
using CmsPath = CMS.IO.Path;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Reads and writes the file that holds the id of the newest rebuild of an index.
/// </summary>
/// <remarks>
/// The file sits in the index's storage folder next to the generation folders. It is a file, so
/// <see cref="GenerationStorageStrategy.GetExistingIndices"/> (folders only) never parses it, and
/// <see cref="GenerationStorageStrategy.PerformCleanup"/> (the trash folder only) never removes it.
/// It goes through <c>CMS.IO</c>, so it works on local disk, Azure Blob storage and Amazon S3.
/// Servers that keep their own copy of the index each write their own file.
/// </remarks>
internal static class LuceneRebuildIdFile
{
    internal const string FILE_NAME = "rebuild-id.txt";


    /// <summary>
    /// Creates the id of a new rebuild. The ids are version 7 GUIDs, which start with their creation time, so every
    /// server orders two rebuilds the same way (see <see cref="IsNewer"/>).
    /// </summary>
    internal static Guid NewId() => Guid.CreateVersion7();


    /// <summary>
    /// Creates the id of a new rebuild that is newer than <paramref name="recorded"/>, the id of the last rebuild,
    /// even when that rebuild came from a server whose clock is ahead of this one.
    /// </summary>
    internal static Guid NewIdAfter(Guid? recorded)
    {
        var id = NewId();
        if (recorded is not { } last || last.Version != 7 || IsNewer(id, last))
        {
            return id;
        }

        // The first 48 bits of a version 7 id are its time in Unix milliseconds.
        byte[] bytes = last.ToByteArray(bigEndian: true);
        long milliseconds = 0;
        for (int i = 0; i < 6; i++)
        {
            milliseconds = (milliseconds << 8) | bytes[i];
        }

        return Guid.CreateVersion7(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds + 1));
    }


    /// <summary>
    /// Indicates whether rebuild <paramref name="id"/> started after rebuild <paramref name="other"/>. Ids that are
    /// not version 7 GUIDs can't be ordered and are never newer.
    /// </summary>
    /// <remarks>
    /// Compares the creation time, then the random part, so two ids created in the same millisecond still have one
    /// order. Servers whose clocks differ still agree on it, though it may then not be the order the rebuilds
    /// really started in.
    /// </remarks>
    internal static bool IsNewer(Guid id, Guid other) =>
        id.Version == 7 && other.Version == 7
            && id.ToByteArray(bigEndian: true).AsSpan().SequenceCompareTo(other.ToByteArray(bigEndian: true)) > 0;


    internal static string GetPath(string indexStoragePathRoot) =>
        CmsPath.Combine(indexStoragePathRoot, FILE_NAME).Replace('\\', '/');


    /// <summary>
    /// Writes the id, replacing the id of any earlier rebuild.
    /// </summary>
    internal static void Write(string indexStoragePathRoot, Guid rebuildId)
    {
        if (!CmsDirectory.Exists(indexStoragePathRoot))
        {
            CmsDirectory.CreateDirectory(indexStoragePathRoot);
        }

        CmsFile.WriteAllText(GetPath(indexStoragePathRoot), rebuildId.ToString("D"));
    }


    /// <summary>
    /// Reads the id of the newest rebuild, or <see langword="null"/> when there is no file or it holds no id.
    /// </summary>
    internal static Guid? Read(string indexStoragePathRoot)
    {
        // Other threads and servers write the file: do not use metadata cached for this thread.
        StorageMetadataCache.Clear();

        string path = GetPath(indexStoragePathRoot);
        if (!CmsFile.Exists(path))
        {
            return null;
        }

        return Guid.TryParse(CmsFile.ReadAllText(path).Trim(), out var id) ? id : null;
    }


    internal static bool Exists(string indexStoragePathRoot) => CmsFile.Exists(GetPath(indexStoragePathRoot));


    /// <summary>
    /// Indicates whether a rebuild of the index did not finish: a rebuild id file sits next to an
    /// unpublished generation.
    /// </summary>
    internal static bool IsRebuildInterrupted(IndexStorageContext storageContext) =>
        Exists(storageContext.IndexStoragePathRoot) && storageContext.TryGetUnpublishedIndex() is not null;


    /// <summary>
    /// Logs a warning for each index whose last rebuild was not published. Called at startup.
    /// </summary>
    internal static void WarnAboutInterruptedRebuilds(IEnumerable<LuceneIndex> indices, IEventLogService eventLogService)
    {
        foreach (var index in indices)
        {
            if (IsRebuildInterrupted(index.StorageContext))
            {
                eventLogService.LogWarning("Kentico.Xperience.Lucene", "INDEX_REBUILD_INTERRUPTED",
                    $"The last rebuild of index [{index.IndexName}] is not published yet. Search serves the previously published index. The rebuild may still be running on another instance or waiting for queued items; if not, the application restarted while it ran, its publish failed, or it was stopped. Check the Event log for its progress before you rebuild the index again.");
            }
        }
    }
}
