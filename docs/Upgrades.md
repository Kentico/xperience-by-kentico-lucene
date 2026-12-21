# Upgrades

## 16.0.1 -> 16.0.2

No code changes are needed. Public APIs don't change.

Fixed:

- Once an index has been published, search no longer returns empty results during a rebuild or after a failed one. A rebuild keeps the published index until the new one is complete. A rebuild where the indexing strategy fails for only some items is still published, without those items; see "Changed behavior" for when a rebuild is not published ([#173](https://github.com/Kentico/xperience-by-kentico-lucene/issues/173), [#246](https://github.com/Kentico/xperience-by-kentico-lucene/issues/246)).
- A rebuild that queues no items now publishes an empty index. A rebuild split over several queue runs is published once, at its end ([#242](https://github.com/Kentico/xperience-by-kentico-lucene/issues/242)).
- When a rebuild starts while an older one is still queued, the older one stops and isn't published. This applies on one server and on servers that share index storage ([#246](https://github.com/Kentico/xperience-by-kentico-lucene/issues/246)).
- `ILuceneClient.UpsertRecords` and `DeleteRecords` changes are visible in search at once on the server that made the call, and on other servers that share index storage ([#242](https://github.com/Kentico/xperience-by-kentico-lucene/issues/242)).
- Content updates processed during a rebuild are no longer lost when the rebuild doesn't finish. Updates still waiting in the queue are lost on a restart, as before.

Changed behavior:

- A delete or unpublish event, and a strategy that returns `null` from `MapToLuceneDocumentOrNull`, now remove only that language variant of the item. Before, they removed the item in every language ([#257](https://github.com/Kentico/xperience-by-kentico-lucene/issues/257)). `ILuceneClient.DeleteRecords` still removes every language. A custom `ILuceneClient` implementation still receives `DeleteRecords` calls for queued deletes.
- An exception thrown by an indexing strategy is logged for that item, and the rest of the batch is indexed. Before, it dropped the whole batch (up to 100 items).
- A rebuild publishes unless every item failed. If some items fail, the index is published without them and the Event log shows how many. If every item fails, the previous index stays published and an error is logged.
- A rebuild isn't published when a content change during it could not be written to the rebuilt index, or when processing was canceled before all its items were indexed. The previous index stays published and an error is logged; rebuild the index again.
- Whether index operations are replayed to other web farm servers now follows `StorageHelper.IsSharedStorage` instead of `StorageHelper.IsExternalStorage`. This changes behavior only for an index folder mapped to a file system provider registered as shared (`StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true)`): operations are no longer replayed, and a search cache invalidation is broadcast instead.
- Two index generations are kept, so index storage takes roughly twice the space.
- A custom `ILuceneTaskProcessor` doesn't receive end-of-rebuild markers (items without an item to index). The default processor handles them after the custom one, so a rebuild through a custom processor that passes its items on to the default one is also published once it is complete. A rebuild is not published unless all its items reach the default processor.
- The Event log shows when a rebuild starts, is published or is replaced by a newer one, and how many of its items failed. At startup, a warning names each index whose last rebuild wasn't published.
- A horizontally scaled Azure App Service needs the index folder mapped to external storage (recommended) or to a file system provider registered as shared. See [Index Storage](Index-Storage.md#scaled-out-azure-app-service).

Known limits:

- A restart during a rebuild loses that rebuild. Search keeps the previous results; run the rebuild again.
- An unpublished generation left by such a rebuild stays, and receives content updates, until the next rebuild removes it.
- With storage shared by several instances, a rebuild replaced by a newer one on another instance can still write the batch it is processing to the new rebuild's index. The new rebuild rewrites the same items.
- Coordination between instances is best effort: storage operations are not transactional. When rebuilds started on several instances at the same moment end with a skipped or missing publish, run the rebuild again.
- Two instances can still write the same shared index folder at the same time for different events.
- With storage shared by several instances, when a content change can't be written to a rebuild in progress and the storage also can't record that, only the instance that wrote the change knows. Another instance can still publish that rebuild.
- A rebuild still removes documents added only through `ILuceneClient.UpsertRecords`.
- Until the first rebuild of an index is published, search returns no results, and content changes are written only to the unpublished generation.
- On Azure Blob Storage and Amazon S3, publishing copies the files of the new generation one by one. A search that opens the index during the copy can fail or see part of it.
- When the last language variant of a reusable content item is deleted, a page that linked to it keeps its document in that language until the page is published again or the index is rebuilt. By then the item's links are gone, so `FindItemsToReindex` finds no linking pages. Before, deleting an earlier variant of the item removed the page's documents in every language, which hid this ([#158](https://github.com/Kentico/xperience-by-kentico-lucene/issues/158)).

## 16.0.0 -> 16.0.1

No code changes are needed.

Changed behavior:

- A rebuild now checks the index's languages first. If a language isn't an existing content language code name (for example the culture code `en-US` instead of `en`), the rebuild throws an `InvalidOperationException` that names the missing languages, and the index is left unchanged. Before, the rebuild failed later in the content query, after the published index had already been reset. The administration shows an error and logs the details to the Event log. Fix the index's languages, then rebuild.
- Index storage on Amazon S3: republishing a generation and overwriting existing index files now work. For every storage provider, moving an index folder now copies files with overwrite, and index files open read-write.

## 15.x -> 16.0.0

Requires .NET 10 and Xperience by Kentico 31.6.0 or newer. See the [Library Version Matrix](../README.md#library-version-matrix).

Removed obsolete API:

- `LuceneIndexItemInfo.LuceneIndexItemChannelName`. Use `LuceneIncludedPathItemInfo.LuceneIncludedPathItemChannelName`.
- The 5-parameter `LuceneIndexModel` constructor. Use the constructor that also takes the channels.
- `LuceneIndexModel.ChannelName` and `LuceneConfigurationModel.ChannelName`. Use `WebsiteChannelName` on items of `Channels`.
- `LuceneIndexModel.Paths` and `LuceneConfigurationModel.Paths`. Use `IncludedPaths` on items of `Channels`.
- `LuceneIndex.WebSiteChannelName`. Since 13.0.0 it returned an empty string. To get an index's channel names, call `ILuceneConfigurationStorageService.GetIndexDataOrNullAsync(index.Identifier)` and read `WebsiteChannelName` on items of `Channels`.
- `LuceneIndexConfigurationComponent`, `LuceneIndexConfigurationComponentProperties` and `LuceneIndexConfigurationComponentClientProperties`. No public replacement: the library has not used this form component since 13.0.0, and its successor is internal.

The library now saves code generation settings on its module classes (`KenticoLucene.*`). If you use Continuous Integration, the first start after upgrading changes the six `@global/cms.class/kenticolucene.*.xml` files in your CI repository (a new `<ClassCodeGenerationSettings>` element). Store and commit them once. Lucene objects and their file names don't change.

New index setting **Use language fallbacks** (`LuceneIndexModel.UseLanguageFallbacks`), stored in the new `LuceneIndexItemUseLanguageFallbacks` field of `KenticoLucene.LuceneIndexItem`. The library adds the field on the first start after upgrading. It defaults to `true` for new and existing indexes, which matches how earlier versions rebuilt indexes, so no action is needed. Set it to `false` and rebuild to index only content in the index's selected languages. See [Managing search indexes](Managing-Indexes.md).

New index field **Display Name** (`LuceneIndexModel.DisplayName`, `LuceneIndex.DisplayName`), stored in the new `LuceneIndexItemDisplayName` field of `KenticoLucene.LuceneIndexItem` and added on the first start after upgrading. It is optional and shown in the administration only; an empty value is stored as empty, never copied from the code name. Existing indexes have no display name after upgrading: the administration shows their code name with a **No display name** tag (`CodeName (no display name)` in breadcrumbs and side navigation, **Not set** in the listing) until you set one in **Configuration > Index settings**. If you use Continuous Integration, store and commit `@global/cms.class/kenticolucene.luceneindexitem.xml` once.

Strategies can override the new `ILuceneIndexingStrategy.GetSearchFieldDescriptors()` to offer typed filters for their fields in the index Search tab. The default returns no descriptors.

Changed behavior:

- Related items from `FindItemsToReindex` are now filtered by the index config, the same rules a rebuild uses.
- Hand-built `IndexEventWebPageItemModel` instances need matching channel, language, tree path and content type names. Hand-built `IndexEventReusableItemModel` instances need a matching content type and language. Other items are skipped without a log message.
- Rebuild indexes that use a custom strategy after upgrading. Items it added to the wrong index are no longer updated or removed by events.
- Analyzers now default to `LuceneVersion.LUCENE_48`, as documented. Earlier versions used `LUCENE_30` unless you called `SetAnalyzerLuceneVersion`. If you never called it, rebuild your indexes after upgrading so indexed terms match how queries are analyzed. See [Text analyzing](Text-analyzing.md).

`ILuceneIndexingStrategy` methods now receive the index they are called for and a cancellation token. One strategy can serve several indexes, and these methods are called once per index. The new `LuceneReindexContext` and `LuceneDocumentMappingContext` types have an `IndexName` property and may gain optional properties in future versions.

Update the overrides in your custom strategies (`DefaultLuceneIndexingStrategy` subclasses or `ILuceneIndexingStrategy` implementations):

Before:

```csharp
public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item)
{
    // ...
}

public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem)
{
    // ...
}

public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem)
{
    // ...
}
```

After:

```csharp
public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
{
    // context.IndexName is the index the document is created for.
    // Pass cancellationToken to content queries.
    // ...
}

public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)
{
    // ...
}

public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)
{
    // ...
}
```

Calls to `base` must pass the new arguments, for example `base.MapToLuceneDocumentOrNull(item, context, cancellationToken)`. See [Keeping indexed related content up to date](Custom-index-strategy.md#keeping-indexed-related-content-up-to-date) for an example that uses `context.IndexName` to query the index's channels.

## 12.5.0 -> 13.0.1

The core custom module tables have been updated to add multi-channel search support.

After installing the v13.0.1 NuGet package, you will need to remove the existing Lucene database tables and resources. Your index definitions will then need to be re-created. You can clean up the old data by running the following SQL:

```sql
drop table KenticoLucene_LuceneContentTypeItem
drop table KenticoLucene_LuceneIncludedPathItem
drop table KenticoLucene_LuceneIndexLanguageItem
drop table KenticoLucene_LuceneIndexItem
drop table KenticoLucene_LuceneIndexAssemblyVersionItem
drop table KenticoLucene_LuceneReusableContentTypeItem
 
 
delete
FROM [dbo].[CMS_Class] where ClassName like 'KenticoLucene%'
 
delete
from [CMS_Resource] where ResourceName = 'CMS.Integration.Lucene'
```

After cleaning up the old data, restart the application. This will install new tables for the Lucene Search integration. You can then re-create your indexes. If you use the same names for the indexes, they should retain the indexed data from the previous versions.

## 12.5.0 → 13.0.0

The 13.0.0 package was published but contains issues with the Lucene Search integration.
We recommend upgrading directly to 13.0.1 instead of installing 13.0.0.

## 3.0.0 -> 4.0.0

The core custom module tables have been renamed to align with Kentico's naming conventions.

- `Lucene_LuceneContentTypeItem` -> `KenticoLucene_LuceneContentTypeItem`
- `Lucene_LuceneIncludedPathItem` -> `KenticoLucene_LuceneIncludedPathItem`
- `Lucene_LuceneIndexLanguageItem` -> `KenticoLucene_LuceneIndexLanguageItem`
- `Lucene_LuceneIndexItem` -> `KenticoLucene_LuceneIndexItem`

Installing the v4.0.0 NuGet package will automatically install the new custom module classes and create their tables,
but it will not migrate your index definitions, which will need to be re-created.

After re-creating your indexes, you can clean up the old data by running the following SQL:

```sql
drop table Lucene_LuceneContentTypeItem
drop table Lucene_LuceneIncludedPathItem
drop table Lucene_LuceneIndexLanguageItem
drop table Lucene_LuceneIndexItem

delete
FROM [dbo].[CMS_Class] where ClassName like 'lucene%'
```

If you are using Xperience's CI feature, you will want to [run a CI store](https://docs.xperience.io/xp/developers-and-admins/ci-cd/continuous-integration#ContinuousIntegration-Storeobjectdatatotherepository) to automatically remove the old CI repository files.

## Uninstall

This integration programmatically inserts custom module classes and their configuration into the Xperience solution on startup (see `LuceneModuleInstaller.cs`).

To remove this configuration and the added database tables perform one of the following sets of changes to your solution:

### Using Continuous Integration (CI)

1. Remove the `Kentico.Xperience.Lucene` NuGet package from the solution
1. Remove any code references to the package and recompile your solution
1. If you are using Xperience's Continuous Integration (CI), delete the files with the paths from your CI repository folder:

   - `\App_Data\CIRepository\@global\cms.class\kenticolucene.*\**`
   - `\App_Data\CIRepository\@global\cms.class\kentico.xperience.lucene\**`
   - `\App_Data\CIRepository\@global\kenticolucene.*\**`

1. Run a CI restore, which will clean up the database tables and `CMS_Class` records.

### No Continuous Integration

If you are not using CI run the following SQL _after_ removing the NuGet package from the solution:

```sql
drop table KenticoLucene_LuceneContentTypeItem
drop table KenticoLucene_LuceneIncludedPathItem
drop table KenticoLucene_LuceneIndexLanguageItem
drop table KenticoLucene_LuceneIndexItem
drop table KenticoLucene_LuceneIndexAssemblyVersionItem

delete
FROM [dbo].[CMS_Class] where ClassName like 'kenticolucene%'

delete
from [CMS_Resource] where ResourceName = 'Kentico.Xperience.Lucene'
```

> Note: there is currently no way to migrate index configuration in the database between versions of this integration in the case that the database schema includes breaking changes. This feature could be added in a future update.
