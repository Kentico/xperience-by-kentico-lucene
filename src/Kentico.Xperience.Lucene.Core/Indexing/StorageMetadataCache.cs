using CMS.Helpers;

namespace Kentico.Xperience.Lucene.Core.Indexing;

/// <summary>
/// Clears the file metadata that Kentico's Azure Blob and Amazon S3 storage providers cache for the current request.
/// </summary>
/// <remarks>
/// The providers keep each file's ETag, size and existence, and S3 folder listings, in <see cref="RequestStockHelper"/>.
/// Outside an HTTP request those items belong to the thread, so a long-lived thread such as the queue worker keeps
/// them for its whole life and does not see files that other threads or servers changed. The Azure provider then
/// also serves the old content from its local cache. Clearing them makes the next file access read current metadata.
/// The local file system provider caches nothing here.
/// </remarks>
internal static class StorageMetadataCache
{
    // Storage names used by Kentico.Xperience.AzureStorage and Kentico.Xperience.AmazonStorage.
    private const string AZURE_BLOB_INFO = "AzureStorage|BlobInfo|";
    private const string AMAZON_OBJECT_INFO = "AmazonStorage|S3ObjectInfo|";
    private const string AMAZON_OBJECT_LIST = "AmazonStorage|GetObjectList|";


    internal static void Clear()
    {
        RequestStockHelper.DropStorage(AZURE_BLOB_INFO, true);
        RequestStockHelper.DropStorage(AMAZON_OBJECT_INFO, false);
        RequestStockHelper.DropStorage(AMAZON_OBJECT_LIST, false);
    }
}
