# Auto-scaling Support

This integration supports Xperience's [Auto-scaling support](https://docs.kentico.com/x/SI3WCQ). This means that your application can distribute computing among multiple applications and therefore increase the number of requests the project can handle.

## Local File System Storage

When indexes are stored on the **local file system** of separate servers, each server keeps its own copy of the index. The integration uses Xperience web farm tasks to replicate index operations (rebuild, delete, content updates) to all servers, and each server writes its own copy. When servers start rebuilds at about the same time, every server keeps the one that started last.

A **horizontally scaled Azure App Service** is different: its instances share one file system, so they all use the same index folder. Before you scale out, map the index folder to external storage (recommended), or to a file system provider registered as shared (see below). Without either, every instance writes the same index folder and also replays the other instances' operations. See [Index Storage](Index-Storage.md#scaled-out-azure-app-service).

## External or Shared Storage (Azure Blob Storage, Amazon S3)

When Lucene indexes are mapped to an **external shared storage** via [CMS.IO](https://docs.kentico.com/x/4YfWCQ) (e.g., [Azure Blob Storage](https://docs.kentico.com/x/5IfWCQ) or [Amazon S3](https://docs.kentico.com/x/5YfWCQ)), all instances share the same underlying index files. Index operations are **not replicated**: the instance that processes an indexing task writes to the shared storage once. The integration decides this with `StorageHelper.IsSharedStorage` for the index folder, so a file system folder mapped to a provider created with `StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true)` is treated the same way.

Other instances still need to know that the index changed. Each instance caches open index readers in memory, so the integration creates a lightweight **search cache invalidation** web farm task after an index changes (a published rebuild, a reset, a delete, or a processed batch of content updates). The task carries only the index name. Receiving instances drop their cached readers, and the next search opens the current index files from shared storage.

### How instances read the shared index

- **Searches do not call the storage service.** A cached reader keeps its index files open, so searches only read local files.
- **Opening a reader does call the storage service.** After an invalidation, the first search lists the index folders and opens each index file. With the Azure Blob Storage provider, opening a file checks the blob's ETag and downloads the file into the local `App_Data/AzureCache` folder only when the cached copy is missing or out of date. Apart from small commit files, Lucene index files are written once and never changed, so most files are downloaded once per instance.
- **Writes upload when each file is closed.** With the Azure Blob Storage provider, a file is written to the local `App_Data/AzureTemp` folder and uploaded to the blob when Lucene closes it.

### Rebuilds

A rebuild writes a new index generation into its own folder and publishes it by renaming the folder. The previously published generation keeps serving searches until then. Each rebuild has an id, stored in the index folder; when another rebuild starts on any instance, the one still in progress stops and isn't published. When two instances start rebuilds at the same moment, the last one to reach each instance wins there; both index the same content. On blob storage there is no atomic folder rename: the provider copies each file to the new location and then deletes the original. Searches on an instance that has not yet received the invalidation task keep using their already open files from the previous generation until the task arrives.

For instructions on configuring external storage, see [Index Storage](Index-Storage.md).
