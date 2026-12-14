using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

using CMS.Core;
using CMS.Helpers.Synchronization;

using Microsoft.Extensions.Hosting;

using CmsDirectory = CMS.IO.Directory;
using CmsDirectoryInfo = CMS.IO.DirectoryInfo;
using CmsFile = CMS.IO.File;
using CmsPath = CMS.IO.Path;

namespace Kentico.Xperience.Lucene.Core.Indexing;

public interface ILuceneIndexStorageStrategy
{
    /// <summary>
    /// Gets all existing indices.
    /// </summary>
    /// <param name="indexStoragePath">Path root of the index storage.</param>
    public IEnumerable<IndexStorageModel> GetExistingIndices(string indexStoragePath);

    /// <summary>
    /// Formats path of an index in a specified generation.
    /// </summary>
    /// <param name="indexRoot">Root path of the index.</param>
    /// <param name="generation">Indexing generation.</param>
    /// <param name="isPublished">Parameter specifying whether the index has been published.</param>
    public string FormatPath(string indexRoot, int generation, bool isPublished);

    /// <summary>
    /// Formats path of a taxonomy of an index in a specified generation.
    /// </summary>
    /// <param name="indexRoot">Root path of the index.</param>
    /// <param name="generation">Indexing generation.</param>
    /// <param name="isPublished">Parameter specifying whether the taxonomy has been published.</param>
    public string FormatTaxonomyPath(string indexRoot, int generation, bool isPublished);

    /// <summary>
    /// Publishes the index.
    /// </summary>
    /// <param name="storage">Index storage model.</param>
    public void PublishIndex(IndexStorageModel storage);

    /// <summary>
    /// Schedules removal of files of an index.
    /// </summary>
    /// <param name="storage">Index storage model.</param>
    public bool ScheduleRemoval(IndexStorageModel storage);

    /// <summary>
    /// Performs cleanup of files of an index.
    /// </summary>
    /// <param name="indexStoragePath">Path root of the index storage.</param>
    public bool PerformCleanup(string indexStoragePath);

    /// <summary>
    /// Deletes all files associated with an index.
    /// </summary>
    /// <param name="indexStoragePath">Path root of the index storage.</param>
    public Task<bool> DeleteIndex(string indexStoragePath);
}

internal class GenerationStorageStrategy : ILuceneIndexStorageStrategy
{
    private const string IndexDeletionDirectoryName = ".trash";

    private readonly IEventLogService eventLogService;
    private readonly IHostEnvironment environment;

    public GenerationStorageStrategy()
        : this(Service.Resolve<IEventLogService>(), Service.Resolve<IHostEnvironment>())
    {
    }

    internal GenerationStorageStrategy(IEventLogService eventLogService, IHostEnvironment environment)
    {
        this.eventLogService = eventLogService;
        this.environment = environment;
    }

    /// <remarks>
    /// Returns one model per index folder. Its taxonomy path always carries the index folder's own published
    /// flag, whether or not that taxonomy folder exists. A taxonomy folder of the other flag belongs to a
    /// different state of the generation (one being published, or a stray left behind by a race) and must
    /// never be paired with this index: its facet ordinals do not match the index's documents. Within a
    /// generation the unpublished folder is listed first, so <c>MaxBy(Generation)</c> picks the generation
    /// a rebuild is writing into.
    /// </remarks>
    public IEnumerable<IndexStorageModel> GetExistingIndices(string indexStoragePath)
    {
        if (!CmsDirectory.Exists(indexStoragePath))
        {
            return [];
        }

        return CmsDirectory.GetDirectories(indexStoragePath)
            .Select(ParseIndexStorageModel)
            .Where(x => x.Success && string.IsNullOrWhiteSpace(x.Result!.TaxonomyName))
            .Select(x => x.Result!)
            .DistinctBy(x => (x.Generation, x.IsPublished))
            .OrderBy(x => x.Generation)
            .ThenBy(x => x.IsPublished)
            .Select(x => new IndexStorageModel(
                FormatPath(indexStoragePath, x.Generation, x.IsPublished),
                FormatTaxonomyPath(indexStoragePath, x.Generation, x.IsPublished),
                x.Generation,
                x.IsPublished))
            .ToList();
    }

    public string FormatPath(string indexRoot, int generation, bool isPublished) =>
        CmsPath.Combine(indexRoot, $"i-g{generation:0000000}-p_{isPublished}").Replace('\\', '/');

    public string FormatTaxonomyPath(string indexRoot, int generation, bool isPublished) =>
        CmsPath.Combine(indexRoot, $"i-g{generation:0000000}-p_{isPublished}_taxonomy").Replace('\\', '/');

    /// <remarks>
    /// <para>
    /// Publishing is a no-op when the generation is already published or its unpublished index folder no
    /// longer exists - for example when the last generation was already published, so the caller asked to
    /// publish a generation nobody created, or a concurrent reset removed it.
    /// </para>
    /// <para>
    /// Any folder already sitting at a published destination of this generation is a stale copy (a stray
    /// left behind by an earlier race, or a superseded publish) and is moved to the trash first. Keeping it
    /// would either fail the rename or pair the new index with a taxonomy whose ordinals do not match it.
    /// </para>
    /// <para>
    /// The taxonomy folder is renamed before the index folder. Readers discover the published generation by
    /// its index folder, so by the time a reader can see the published index its taxonomy is already in
    /// place; renaming the index first opened a window where a reader saw a published index without its
    /// published taxonomy.
    /// </para>
    /// <para>
    /// Folder checks use <see cref="FolderExists"/> and renames use <see cref="MoveFolder"/> instead of
    /// <c>CMS.IO.Directory.Exists</c> and <c>Move</c>. Kentico's Azure Blob storage provider matches a folder
    /// by name prefix, so <c>i-g0000001-p_True</c> "exists" once <c>i-g0000001-p_True_taxonomy</c> does,
    /// and the index rename after the taxonomy rename would fail with "already exists".
    /// </para>
    /// </remarks>
    public void PublishIndex(IndexStorageModel storage)
    {
        if (storage.IsPublished)
        {
            return;
        }

        bool lockAcquired = false;
        var fileLock = new FileLock(LuceneIndexLockHelper.GetLockFilePath(storage.Path, environment));

        try
        {
            lockAcquired = fileLock.WaitForLock(LuceneIndexLockHelper.LOCK_WAIT_TIMEOUT);

            string root = GetParentPath(storage.Path);
            string sourceTaxonomyPath = FormatTaxonomyPath(root, storage.Generation, false);
            string publishedPath = FormatPath(root, storage.Generation, true);
            string publishedTaxonomyPath = FormatTaxonomyPath(root, storage.Generation, true);

            if (!FolderExists(storage.Path))
            {
                Trace.WriteLine($"P={storage.Path}: nothing to publish", $"GenerationStorageStrategy.{nameof(PublishIndex)}");
                return;
            }

            // Index first: if its stale copy cannot be moved away (e.g. still held by a reader on another
            // server), nothing has changed yet and the previously published generation stays intact.
            MoveToTrashWithRetry(root, publishedPath, $"{storage.Generation:0000000}_published");
            MoveToTrashWithRetry(root, publishedTaxonomyPath, $"{storage.Generation:0000000}_published_taxon");

            bool taxonomyMoved = false;
            if (FolderExists(sourceTaxonomyPath))
            {
                MoveWithRetry(sourceTaxonomyPath, publishedTaxonomyPath);
                taxonomyMoved = true;
            }

            try
            {
                MoveWithRetry(storage.Path, publishedPath);
            }
            catch (IOException)
            {
                // Restore the taxonomy folder so the generation stays consistently unpublished and can be
                // published again later.
                if (taxonomyMoved)
                {
                    try
                    {
                        MoveFolder(publishedTaxonomyPath, sourceTaxonomyPath);
                    }
                    catch (IOException rollbackEx)
                    {
                        eventLogService.LogError(nameof(GenerationStorageStrategy), nameof(PublishIndex),
                            $"Could not restore the taxonomy folder '{publishedTaxonomyPath}' to '{sourceTaxonomyPath}' after a failed index publish. {rollbackEx.Message}");
                    }
                }

                throw;
            }
        }
        finally
        {
            if (lockAcquired)
            {
                fileLock.Release();
            }
        }
    }


    /// <summary>
    /// Indicates whether a folder with exactly this name exists in its parent folder.
    /// </summary>
    /// <remarks>
    /// Use instead of <c>CMS.IO.Directory.Exists</c> for generation folders. Kentico's Azure Blob storage
    /// provider lists blobs with the path as a prefix (no trailing slash), so it reports
    /// <c>i-g0000001-p_True</c> as existing when only <c>i-g0000001-p_True_taxonomy</c> does. Listing the
    /// parent's subfolders is exact on every provider. Names compare ignoring case: Azure lowercases paths.
    /// </remarks>
    internal static bool FolderExists(string path)
    {
        string normalized = path.Replace('\\', '/').TrimEnd('/');
        string root = GetParentPath(normalized);
        if (root.Length == 0 || !CmsDirectory.Exists(root))
        {
            return false;
        }

        return ContainsFolder(CmsDirectory.GetDirectories(root), GetFolderName(normalized));
    }


    /// <summary>
    /// Indicates whether one of the paths ends with exactly the given folder name, ignoring case.
    /// </summary>
    internal static bool ContainsFolder(IEnumerable<string> folderPaths, string name) =>
        folderPaths.Any(x => string.Equals(GetFolderName(x), name, StringComparison.OrdinalIgnoreCase));


    /// <summary>
    /// Gets the last segment of a folder or file path. Accepts either separator and a trailing separator.
    /// </summary>
    internal static string GetFolderName(string path)
    {
        string trimmed = path.TrimEnd('/', '\\');
        int separator = trimmed.LastIndexOfAny(['/', '\\']);

        return separator < 0 ? trimmed : trimmed[(separator + 1)..];
    }


    /// <summary>
    /// Renames a generation folder.
    /// </summary>
    /// <remarks>
    /// On local storage this is <c>CMS.IO.Directory.Move</c>, an atomic rename. On external storage it copies
    /// the folder's files and then deletes the source, as the provider's own move does, but it checks the
    /// destination with <see cref="FolderExists"/>. Kentico's Azure provider refuses to move to
    /// <c>i-g0000001-p_True</c> when <c>i-g0000001-p_True_taxonomy</c> exists, because its existence check
    /// matches by name prefix. Generation folders hold only files. A failed copy removes the partial
    /// destination and leaves the source intact.
    /// </remarks>
    private static void MoveFolder(string source, string destination)
    {
        if (!CMS.IO.StorageHelper.IsExternalStorage(source))
        {
            CmsDirectory.Move(source, destination);
            return;
        }

        if (!FolderExists(source))
        {
            throw new DirectoryNotFoundException($"Path '{source}' does not exist.");
        }

        if (FolderExists(destination))
        {
            throw new IOException($"Path '{destination}' already exists.");
        }

        CmsDirectory.CreateDirectory(destination);
        try
        {
            foreach (string file in CmsDirectory.GetFiles(source))
            {
                // Overwrite: the destination is new, but Kentico's Amazon S3 provider keeps "exists" cached for the
                // files of a folder it deleted earlier in the same request, and a plain copy skips "existing" files.
                CmsFile.Copy(file, CmsPath.Combine(destination, GetFolderName(file)), true);
            }
        }
        catch
        {
            TryDeleteFolder(destination);
            throw;
        }

        CmsDirectory.Delete(source, true);
    }


    private static void TryDeleteFolder(string path)
    {
        try
        {
            CmsDirectory.Delete(path, true);
        }
        catch (IOException)
        {
            // Best effort: the next publish moves a leftover destination to the trash first.
        }
    }


    /// <summary>
    /// Moves a folder, if it exists, into the trash folder under a unique name, retrying a locked folder.
    /// </summary>
    private void MoveToTrashWithRetry(string root, string folder, string label)
    {
        if (!FolderExists(folder))
        {
            return;
        }

        MoveWithRetry(folder, GetTrashPath(root, label));
    }


    /// <summary>
    /// Gets a unique destination inside the trash folder, creating the trash folder when needed. Unique names
    /// keep a folder whose deletion failed earlier (still locked) from blocking later removals.
    /// </summary>
    private static string GetTrashPath(string root, string label)
    {
        string trashRoot = CmsPath.Combine(root, IndexDeletionDirectoryName);
        if (!CmsDirectory.Exists(trashRoot))
        {
            CmsDirectory.CreateDirectory(trashRoot);
        }

        return CmsPath.Combine(trashRoot, $"{label}_{Guid.NewGuid():N}").Replace('\\', '/');
    }


    /// <summary>
    /// Gets the index root from the path of one of its generation folders.
    /// </summary>
    private static string GetParentPath(string generationPath)
    {
        string trimmed = generationPath.Replace('\\', '/').TrimEnd('/');
        int separator = trimmed.LastIndexOf('/');

        return separator < 0 ? string.Empty : trimmed[..separator];
    }

    /// <summary>
    /// Renames a generation folder, retrying briefly when the source is still reported as locked.
    /// </summary>
    /// <remarks>
    /// A cached search reader holds OS handles inside the folder, and on Windows that blocks the rename with
    /// an <see cref="IOException"/> ("Access to the path ... is denied"). Callers now invalidate the search
    /// cache and wait for its readers to be disposed before publishing, so this is only a backstop for
    /// handles this process does not own - a reader on another web farm server, an antivirus scanner, or an
    /// open writer. Only a lock-shaped failure is retried; anything else fails on the first attempt.
    /// </remarks>
    private void MoveWithRetry(string source, string destination)
    {
        const int numberOfAttempts = 3;
        const int millisecondsRetryDelay = 100;

        for (int attempt = 1; attempt <= numberOfAttempts; attempt++)
        {
            try
            {
                MoveFolder(source, destination);
                return;
            }
            catch (IOException ioex)
            {
                if (attempt == numberOfAttempts || !IsFolderLocked(ioex))
                {
                    eventLogService.LogError(nameof(GenerationStorageStrategy), nameof(PublishIndex),
                        $"Could not move '{source}' to '{destination}'. {ioex.Message}");
                    throw;
                }

                Trace.WriteLine($"OP={source} NP={destination} A={attempt}: {ioex.Message}", $"GenerationStorageStrategy.{nameof(MoveWithRetry)}");
                Thread.Sleep(millisecondsRetryDelay * attempt);
            }
        }
    }


    /// <summary>
    /// Indicates whether the exception is the operating system reporting the folder as held by another
    /// handle - the only failure a retry can help with.
    /// </summary>
    /// <remarks>
    /// Retrying anything else only wastes time and, on Azure Blob Storage, transactions: a missing folder, a
    /// full disk or a throttled request fails identically on every attempt, and a partially completed
    /// copy-and-delete (which is how a "rename" is implemented there) is not safe to repeat blindly. Note
    /// that <see cref="FileNotFoundException"/> and <see cref="DirectoryNotFoundException"/> both derive from
    /// <see cref="IOException"/>, so they have to be excluded explicitly.
    /// </remarks>
    private static bool IsFolderLocked(IOException ex)
    {
        const int errorAccessDenied = 0x05;
        const int errorSharingViolation = 0x20;
        const int errorLockViolation = 0x21;

        if (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }

        return (ex.HResult & 0xFFFF) is errorAccessDenied or errorSharingViolation or errorLockViolation;
    }

    public bool ScheduleRemoval(IndexStorageModel storage)
    {
        bool pathLockAcquired = false;

        var fileLock = new FileLock(LuceneIndexLockHelper.GetLockFilePath(storage.Path, environment));

        try
        {
            pathLockAcquired = fileLock.WaitForLock(LuceneIndexLockHelper.LOCK_WAIT_TIMEOUT);

            (string? path, string? taxonomyPath, int generation, bool published) = storage;

            string root = GetParentPath(path);
            string label = $"{generation:0000000}_{(published ? "published" : "unpublished")}";

            string? delPath = null;
            if (FolderExists(path))
            {
                delPath = GetTrashPath(root, label);
                try
                {
                    CmsDirectory.Move(path, delPath);
                    Trace.WriteLine($"OP={path} NP={delPath}: removal scheduled", $"GenerationStorageStrategy.ScheduleRemoval");
                }
                catch (IOException ioex)
                {
                    Trace.WriteLine($"OP={path} NP={delPath}: {ioex}", $"GenerationStorageStrategy.ScheduleRemoval");
                    // fail, directory is possibly locked by reader
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(taxonomyPath) && FolderExists(taxonomyPath))
            {
                string delPathTaxon = GetTrashPath(root, $"{label}_taxon");
                try
                {
                    CmsDirectory.Move(taxonomyPath, delPathTaxon);
                    Trace.WriteLine($"OP={taxonomyPath} NP={delPathTaxon}: removal scheduled", $"GenerationStorageStrategy.ScheduleRemoval");
                }
                catch (IOException ioex)
                {
                    // fail, directory is possibly locked by reader
                    Trace.WriteLine($"OP={taxonomyPath} NP={delPathTaxon}: {ioex}", $"GenerationStorageStrategy.ScheduleRemoval");

                    // restore index
                    if (delPath is not null)
                    {
                        // Its taxonomy folder is still in place, so the exact-name move is needed on Azure.
                        MoveFolder(delPath, path);
                    }
                    return false;
                }
            }

            return RemoveStrayTaxonomies(root, generation);
        }
        finally
        {
            if (pathLockAcquired)
            {
                fileLock.Release();
            }
        }
    }

    /// <summary>
    /// Moves every taxonomy folder of the generation that has no index folder with the same published flag to
    /// the trash. Such a folder is never paired with an index (see <see cref="GetExistingIndices"/>), so nothing
    /// else would ever remove it, and a later publish of the generation would collide with it.
    /// </summary>
    /// <returns><see langword="false"/> when a stray folder could not be moved.</returns>
    private bool RemoveStrayTaxonomies(string root, int generation)
    {
        if (!CmsDirectory.Exists(root))
        {
            return true;
        }

        bool success = true;
        var strays = CmsDirectory.GetDirectories(root)
            .Select(ParseIndexStorageModel)
            .Where(x => x.Success && x.Result!.Generation == generation && !string.IsNullOrWhiteSpace(x.Result.TaxonomyName))
            .Select(x => x.Result!)
            .Where(x => !FolderExists(FormatPath(root, x.Generation, x.IsPublished)))
            .ToList();

        foreach (var stray in strays)
        {
            string strayPath = stray.Path;
            string delPath = GetTrashPath(root, $"{generation:0000000}_stray_taxon");
            try
            {
                CmsDirectory.Move(strayPath, delPath);
                Trace.WriteLine($"OP={strayPath} NP={delPath}: removal scheduled", $"GenerationStorageStrategy.ScheduleRemoval");
            }
            catch (IOException ioex)
            {
                Trace.WriteLine($"OP={strayPath} NP={delPath}: {ioex}", $"GenerationStorageStrategy.ScheduleRemoval");
                success = false;
            }
        }

        return success;
    }


    public async Task<bool> DeleteIndex(string indexStoragePath)
    {
        if (!CmsDirectory.Exists(indexStoragePath))
        {
            return true;
        }

        bool lockAcquired = false;
        var fileLock = new FileLock(LuceneIndexLockHelper.GetLockFilePath(indexStoragePath, environment));

        try
        {
            lockAcquired = fileLock.WaitForLock(LuceneIndexLockHelper.LOCK_WAIT_TIMEOUT);

            int numberOfRetries = 10;
            int millisecondsRetryDelay = 100;
            int millisecondsAddedToRetryPerRequest = millisecondsRetryDelay * 2;

            for (int i = 0; i < numberOfRetries; i++)
            {
                try
                {
                    Trace.WriteLine($"D={CmsPath.GetFileName(indexStoragePath)}: delete *.*", $"GenerationStorageStrategy.DeleteIndex");
                    CmsDirectory.Delete(indexStoragePath, true);
                    return true;
                }
                catch
                {
                    // Do nothing with exception and retry.
                    // The directory may be locked by another process, but we can not know about it without trying to delete it.
                    // The exact exception is not known and is not written in .NET documentation.

                    await Task.Delay(millisecondsRetryDelay + (millisecondsAddedToRetryPerRequest * numberOfRetries));
                }
            }
            try
            {
                Trace.WriteLine($"D={CmsPath.GetFileName(indexStoragePath)}: delete *.*", $"GenerationStorageStrategy.DeleteIndex");
                CmsDirectory.Delete(indexStoragePath, true);
            }
            catch (Exception ex)
            {
                eventLogService.LogError(nameof(GenerationStorageStrategy), nameof(DeleteIndex), ex.Message);
                return false;
            }

            return true;
        }
        finally
        {
            if (lockAcquired)
            {
                fileLock.Release();
            }
        }
    }

    public bool PerformCleanup(string indexStoragePath)
    {
        string toDeleteDir = CmsPath.Combine(indexStoragePath, IndexDeletionDirectoryName);
        if (!CmsDirectory.Exists(toDeleteDir))
        {
            return true;
        }

        try
        {
            var thrashDir = CmsDirectoryInfo.New(toDeleteDir);
            foreach (var file in thrashDir.GetFiles())
            {
                try
                {
                    Trace.WriteLine($"F={file.Name}: delete", $"GenerationStorageStrategy.PerformCleanup");
                    file.Delete();
                }
                catch
                {
                    // ignored, can't do anything about resource - next iteration will pick resource to delete again
                }
            }

            foreach (var dir in thrashDir.GetDirectories())
            {
                try
                {
                    Trace.WriteLine($"D={dir.Name}: delete *.*", $"GenerationStorageStrategy.PerformCleanup");
                    CmsDirectory.Delete(dir.FullName, true);
                }
                catch
                {
                    // ignored, can't do anything about resource - next iteration will pick resource to delete again
                }
            }
        }
        catch (IOException)
        {
            // directory might be destroyed or inaccessible
            return false;
        }

        return true;
    }


    internal record IndexStorageModelParseResult(string Path, int Generation, bool IsPublished, string? TaxonomyName);
    private sealed record IndexStorageModelParsingResult(
        bool Success,
        [property: MemberNotNullWhen(true, "Success")] IndexStorageModelParseResult? Result
    );
    private static IndexStorageModelParsingResult ParseIndexStorageModel(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return new IndexStorageModelParsingResult(false, null);
        }

        try
        {
            var dirInfo = CmsDirectoryInfo.New(directoryPath);
            if (dirInfo.Name is { Length: > 0 } directoryName)
            {
#pragma warning disable S6444 // Fixed prefixes and a single optional suffix match linearly; a timeout would change existing parsing behavior.
                var matchResult = Regex.Match(directoryName, "i-g(?<generation>[0-9]*)-p_(?<published>(true)|(false))(_(?<taxonomy>[a-z0-9]*)){0,1}", RegexOptions.IgnoreCase | RegexOptions.Singleline);
#pragma warning restore S6444
                switch (matchResult)
                {
                    case { Success: true } r
                        when r.Groups["generation"] is { Success: true, Value: { Length: > 0 } gen } &&
                             r.Groups["published"] is { Success: true, Value: { Length: > 0 } pub }:
                    {
                        string? taxonomyName = null;
                        if (r.Groups["taxonomy"] is { Success: true, Value: { Length: > 0 } taxonomy })
                        {
                            taxonomyName = taxonomy;
                        }

                        if (int.TryParse(gen, out int generation) && bool.TryParse(pub, out bool published))
                        {
                            return new IndexStorageModelParsingResult(true, new IndexStorageModelParseResult(directoryPath, generation, published, taxonomyName));
                        }

                        break;
                    }
                    default:
                    {
                        return new IndexStorageModelParsingResult(false, null);
                    }
                }
            }
        }
        catch
        {
            // low priority, if path cannot be parsed, it is possibly not generated index
            // ignored
        }

        return new IndexStorageModelParsingResult(false, null);
    }
}
