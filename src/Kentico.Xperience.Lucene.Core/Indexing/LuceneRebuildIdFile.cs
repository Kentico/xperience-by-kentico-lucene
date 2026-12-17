using CMS.Core;

using CmsDirectory = CMS.IO.Directory;
using CmsFile = CMS.IO.File;
using CmsPath = CMS.IO.Path;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Reads and writes the file that holds the id of the current rebuild of an index.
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
    /// Creates the id of a new rebuild. Ids are only compared for equality: the last rebuild to write its id is the
    /// current one.
    /// </summary>
    internal static Guid NewId() => Guid.NewGuid();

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
    /// Reads the id of the current rebuild, or <see langword="null"/> when there is no file or it holds no id.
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
