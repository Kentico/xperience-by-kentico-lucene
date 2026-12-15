# Upgrades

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
