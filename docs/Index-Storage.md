# Index Storage

## Overview

Lucene indexes are stored under `App_Data/LuceneSearch` by default. This integration uses the [CMS.IO](https://docs.kentico.com/x/4YfWCQ) abstraction layer for all file operations, which means index storage is not limited to the local file system — it can be mapped to any `CMS.IO`-compatible [storage provider](https://docs.kentico.com/x/44fWCQ) such as [Azure Blob Storage](https://docs.kentico.com/x/5IfWCQ), [Amazon S3](https://docs.kentico.com/x/5YfWCQ) or [custom file system providers](https://docs.kentico.com/x/5ofWCQ).

This makes it possible to:

- **Persist indexes across deployments and restarts**
- **Share indexes across multiple application instances** — all instances read from and write to the same external storage, eliminating the need for synchronization.

## External Storage (Recommended)

Mapping Lucene indexes to an external storage provider is the recommended approach for all cloud and multi-instance deployments.

When external storage is configured:

- Index data **persists across deployments and instance restarts**.
- All application instances **share the same index files** — no duplication.
- Index operations are **not replicated** with web farm tasks (the integration checks `StorageHelper.IsSharedStorage` for the index folder). Only a small invalidation task is sent so other instances reopen the changed index. See [Auto-Scaling](Auto-Scaling.md).
- There is **no need for reindexing** after deployment.

### Using Automatic Storage Path Mapping

Xperience by Kentico provides a [storage path mapping](https://docs.kentico.com/documentation/developers-and-admins/api/files-api-and-cms-io/file-system-providers/storage-path-mapping) system (introduced in version 31.6.0) that automatically routes registered paths to external storage based on the hosting environment. This is the simplest approach if your project already uses `AddXperienceCloudStoragePathMapping()` (SaaS) or `AddAppServiceStoragePathMapping()` (private cloud).

Since the Lucene index path is not a system-registered path, you need to register it as a custom path **before** the mapping call in `Program.cs`:

#### SaaS deployments

```csharp
using CMS.IO;
using Kentico.Xperience.Cloud;
using Kentico.Xperience.Lucene.Core.Store;

// Register the Lucene index path so it participates in automatic storage mapping
builder.Services.AddStoragePathRegistration(
    $"~/{LuceneStorageConstants.LUCENE_INDEX_PATH}/",
    PathType.SharedPersistent);

// Activate automatic storage path mapping (maps all registered SharedPersistent paths to Azure Blob Storage)
builder.Services.AddXperienceCloudStoragePathMapping();
```

#### Private cloud (Azure App Service) deployments

```csharp
using CMS.IO;
using Kentico.Xperience.AzureStorage;
using Kentico.Xperience.Lucene.Core.Store;

// Register the Lucene index path so it participates in automatic storage mapping
builder.Services.AddStoragePathRegistration(
    $"~/{LuceneStorageConstants.LUCENE_INDEX_PATH}/",
    PathType.SharedPersistent);

// Activate automatic storage path mapping (maps all registered SharedPersistent paths to Azure Blob Storage)
builder.Services.AddAppServiceStoragePathMapping(options =>
{
    // Disable mapping in local development to avoid connecting to Azure
    options.IsMappingEnabled = !builder.Environment.IsDevelopment();

    // Route Lucene indexes to a dedicated container with public access disabled
    options.CreateProviderForPath = (PathRegistration registration) =>
    {
        if (registration.MappedPath.StartsWith($"~/{LuceneStorageConstants.LUCENE_INDEX_PATH}/", StringComparison.OrdinalIgnoreCase))
        {
            return AzureStorageProvider.Create("lucene", publicExternalFolderObject: false);
        }

        // Return null to use the default provider for other paths
        return null;
    };
});
```

With this approach, the Lucene indexes are automatically mapped alongside all other system paths — no custom module is needed. The `CreateProviderForPath` callback lets you route Lucene indexes to a dedicated container and explicitly disable public access (`publicExternalFolderObject: false`).

> **Note:** The `AddStoragePathRegistration` call must appear **before** the mapping method call (`AddXperienceCloudStoragePathMapping` / `AddAppServiceStoragePathMapping`) so that the path is included in the mapping.

> **Migrating from a custom module:** If your project currently uses a custom `StorageInitializationModule` and you want to switch to automatic storage path mapping, follow the [Migrate from StorageInitializationModule](https://docs.kentico.com/documentation/developers-and-admins/api/files-api-and-cms-io/file-system-providers/azure-blob-storage#migrate-from-storageinitializationmodule) instructions in the Kentico documentation.

### Using a Custom Storage Module

If your project does not use automatic storage path mapping, or you need more control over which environments and containers are used, you can configure storage in a custom CMS module. This approach uses `StorageHelper.MapStoragePath()` directly to route the Lucene index path to your chosen provider.

The following module maps the Lucene index path to Azure Blob Storage in Kentico SaaS environments and keeps indexes on the local file system during development.

```csharp
using CMS;
using CMS.Core;
using CMS.DataEngine;
using CMS.IO;

using Kentico.Xperience.AzureStorage;
using Kentico.Xperience.Cloud;
using Kentico.Xperience.Lucene.Core.Store;

[assembly: RegisterModule(typeof(LuceneStorageModule))]

/// <summary>
/// Configures Lucene index storage: Azure Blob Storage in cloud environments,
/// local file system during development.
/// </summary>
public class LuceneStorageModule : Module
{
    /// <summary>
    /// Container name within Azure Blob Storage for Lucene indexes.
    /// </summary>
    private const string CONTAINER_NAME = "lucene";

    private IWebHostEnvironment? mEnvironment;

    /// <summary>
    /// Gets the web hosting environment information.
    /// </summary>
    public IWebHostEnvironment Environment => mEnvironment ??= Service.Resolve<IWebHostEnvironment>();

    public LuceneStorageModule()
        : base(nameof(LuceneStorageModule))
    {
    }

    protected override void OnInit()
    {
        base.OnInit();

        if (Environment.IsQa() ||
            Environment.IsUat() ||
            Environment.IsEnvironment(CloudEnvironments.Custom) ||
            Environment.IsEnvironment(CloudEnvironments.Staging) ||
            Environment.IsProduction())
        {
            // Map Lucene indexes to Azure Blob Storage in cloud environments
            MapAzureStoragePath($"~/{LuceneStorageConstants.LUCENE_INDEX_PATH}/");
        }
    }

    /// <summary>
    /// Maps a virtual path to Azure Blob Storage.
    /// </summary>
    private static void MapAzureStoragePath(string path)
    {
        var provider = AzureStorageProvider.Create();

        // Store Lucene indexes in a dedicated container with public access disabled
        provider.CustomRootPath = CONTAINER_NAME;
        provider.PublicExternalFolderObject = false;

        StorageHelper.MapStoragePath(path, provider);
    }
}
```

`IsQa()`, `IsUat()`, and `CloudEnvironments` come from the `Kentico.Xperience.Cloud` package. Adjust the environment checks to match where your application runs.

The `StorageHelper.MapStoragePath()` call redirects all CMS.IO file operations under the specified path to the external provider. In development or local environments, you can skip the mapping and indexes will be stored on the local file system by default.

> **Note:** For general examples of mapping files to external [storage providers](https://docs.kentico.com/x/44fWCQ), see the Kentico documentation:
>
> - [Azure Blob Storage (SaaS)](https://docs.kentico.com/documentation/developers-and-admins/api/files-api-and-cms-io/file-system-providers/azure-blob-storage#azure-blob-storage-for-kenticos-saas)
> - [Azure Blob Storage (private cloud / self-hosted)](https://docs.kentico.com/documentation/developers-and-admins/api/files-api-and-cms-io/file-system-providers/azure-blob-storage#azure-blob-storage-for-private-cloud-deployments)
> - [Amazon S3](https://docs.kentico.com/x/5YfWCQ)
> - [Custom file system providers](https://docs.kentico.com/x/5ofWCQ)

## Local File System

When no external storage is configured, indexes are stored on the local file system under `App_Data/LuceneSearch`. This is suitable for **local development** and **self-hosted single-instance deployments** with persistent disk storage.

Limitations of local storage:

- **Index data is lost on deployment or restart** in environments without persistent disk storage (e.g., [Kentico Xperience SaaS](https://docs.kentico.com/x/saas_overview_xp)).
- **Separate servers each keep their own copy** of the index, and web farm tasks replay every index operation to each server. This works only when every instance has its own disk.
- **Instances that share one file system**, such as a horizontally scaled Azure App Service, must not use the default mapping: every instance would write the same index folder and also replay the other instances' operations. See [Scaled-out Azure App Service](#scaled-out-azure-app-service).

### Scaled-out Azure App Service

The instances of a horizontally scaled Azure App Service share one file system. Map the index folder in one of these ways before you scale out:

- **External storage (recommended):** Azure Blob Storage or Amazon S3, as described in [External Storage](#external-storage-recommended).
- **Shared file system folder:** map the index folder to a file system storage provider registered as shared. Index operations are then not replayed: the instance that processes them writes the shared folder once, and the other instances reopen the changed index, as for external storage.

```csharp
using CMS.IO;
using Kentico.Xperience.Lucene.Core.Store;

StorageHelper.MapStoragePath(
    $"~/{LuceneStorageConstants.LUCENE_INDEX_PATH}/",
    StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true));
```

Servers that each have their own disk can share the index through a network share in the same way. Their default mapping uses each server's own disk, so the mapping must also point the index folder at the share: set the provider's `CustomRootPath` to the share's path. See [custom file system providers](https://docs.kentico.com/x/5ofWCQ).

The library's tests cover a shared file system folder, but its end-to-end tests don't run on a scaled-out Azure App Service. External storage remains the recommended setup for App Service deployments.

## Disk Space and Generations

Each index is stored as generations: folders named `i-g<generation>-p_<published>` (and `_taxonomy` folders for facets). Search reads the newest published generation.

A rebuild keeps the published generation, so search keeps returning the previous results while the rebuild runs. It removes every other generation, writes the new one, and publishes it when all its items are processed. Content updates during a rebuild go to both the published and the new generation.

Because two generations are kept, **index storage takes roughly twice the size of one index**. The index folder also holds a small `rebuild-id.txt` file with the id of the current rebuild, and, after a content change could not be written to a rebuild, a `rebuild-abandoned.txt` file with that rebuild's id. Don't delete them while a rebuild runs.
