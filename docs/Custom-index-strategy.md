# Create a custom index strategy

The primary functionality of this library is enabled through a custom "indexing strategy" which is entirely based on your
content model and search experience. Below we will look at the steps and features available to define this indexing process.

## Implement an index strategy type

Define a custom `DefaultLuceneIndexingStrategy` implementation to customize how pages or content items are processed for indexing.

Your custom implemention of `DefaultLuceneIndexingStrategy` can use dependency injection to define services and configuration used for gathering the content to be indexed. `DefaultLuceneIndexingStrategy` implements `ILuceneIndexingStrategy` and will be [registered as a transient](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection#transient) in the DI container.

## Specify a mapping process

Override the `Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)` method and define a process for mapping custom fields of each content item event provided.

The method is given an `IIndexEventItemModel` which is an abstraction of any item being processed for indexing, which includes both `IndexEventWebPageItemModel` for web page items and `IndexEventReusableItemModel` for reusable content items. Every item specified in the admin UI is rebuilt. In the UI you need to specify one or more language, channel name, indexingStrategy and paths with content types. This strategy than evaluates all web page items specified in the administration.

Let's say we specified `ArticlePage` in the admin UI.
Now we implement how we want to save ArticlePage document in our strategy.

The document is an indexed representation of the webpageItem.

You specify what fields should be indexed in the document by adding this to the document. You later retrieve data from document based on your implementation.

```csharp
public class ExampleSearchIndexingStrategy : DefaultLuceneIndexingStrategy
{
    public static string SORTABLE_TITLE_FIELD_NAME = "SortableTitle";

    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        var document = new Document();

        string sortableTitle = string.Empty;
        string title = string.Empty;

        // IIndexEventItemModel could be a reusable content item or a web page item, so we use
        // pattern matching to get access to the web page item's specific type and fields
        if (item is IndexEventWebPageItemModel webpageItem &&
            string.Equals(indexedModel.ContentTypeName, ArticlePage.CONTENT_TYPE_NAME, StringComparison.OrdinalIgnoreCase))
        {
            // The implementation of GetPage<T>() is detailed below
            var page = await GetPage<ArticlePage>(
                webpageItem.ItemGuid,
                webpageItem.WebsiteChannelName,
                webpageItem.LanguageName,
                ArticlePage.CONTENT_TYPE_NAME);

            if (page is null)
            {
                return null;
            }

            var article = page.ArticlePageArticle.FirstOrDefault();

            if (article == null)
            {
                return null;
            }

            var article = page.ArticlePageArticle.FirstOrDefault();

            sortableTitle = title = article?.ArticleTitle ?? string.Empty;
        }

        document.Add(new TextField(nameof(GlobalSearchResultModel.Title), title, Field.Store.YES));
        document.Add(new StringField(SORTABLE_TITLE_FIELD_NAME, sortableTitle, Field.Store.YES));

        return document;
    }
}
```

Some properties of the `IIndexEventItemModel` are added to the document by default by the library and these can be found in the `BaseDocumentProperties` class.
These can be retrieved from any indexed document, by the value of the constants in that class.

```csharp
// BaseDocumentProperties.cs

public static class BaseDocumentProperties
{
    // View source code for full list
    public const string ID = "ID";
    public const string CONTENT_TYPE_NAME = "ContentTypeName";
    // ...
    // This field is only added to the document if the indexed item is a web page.
    public const string URL = "Url";
}
```

The `URL` field is a relative path by default. You can change this by adding this field manually in the `MapToLuceneDocumentOrNull` method.

```csharp
public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
{
    //...

    var document = new Document();

    // retrieve an absolute URL
    if (item is IndexEventWebPageItemModel webpageItem &&
        string.Equals(indexedModel.ContentTypeName, ArticlePage.CONTENT_TYPE_NAME, StringComparison.OrdinalIgnoreCase))
    {
        string url = string.Empty;
        try
        {
            url = (await urlRetriever.Retrieve(
                webpageItem.WebPageItemTreePath,
                webpageItem.WebsiteChannelName,
                webpageItem.LanguageName)).AbsolutePath;
        }
        catch (Exception)
        {
            // Retrieve can throw an exception when processing a page update LuceneQueueItem
            // and the page was deleted before the update task has processed. In this case, upsert an
            // empty URL
        }

        document.AddStringField(BaseDocumentProperties.URL, url, Field.Store.YES);
    }

    //...
}
```

## Add facets

We can also specify a facet dimension. Which is used in your index querying code if you want to create a faceted search experience.

```csharp
public class ExampleSearchIndexingStrategy : DefaultLuceneIndexingStrategy
{
    public string FacetDimension { get; set; } = "ContentType";

    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        var document = new Document();

        string sortableTitle = string.Empty;
        string title = string.Empty;
        string contentType = string.Empty;

        if (item is IndexEventWebPageItemModel webpageItem &&
            string.Equals(indexedModel.ContentTypeName, ArticlePage.CONTENT_TYPE_NAME, StringComparison.OrdinalIgnoreCase))
        {
            // Same as the first example
            // ...

            contentType = "news";
        }

        // Add the facet value as a facet field
        document.Add(new FacetField(FacetDimension, contentType));

        // Set other fields
        // ...

        return document;
    }

    public override FacetsConfig FacetsConfigFactory()
    {
        var facetConfig = new FacetsConfig();

        facetConfig.SetMultiValued(FacetDimension, true);

        return facetConfig;
    }
}
```

## Data retrieval during indexing

It is up to your implementation how you want to retrieve the content or data to be indexed. However, any web page item could be retrieved using a generic `GetPage<T>` method. In the example below, you specify that you want to retrieve `ArticlePage` item in the provided language on the channel using provided id and content type.

```csharp
public class ExampleSearchIndexingStrategy : DefaultLuceneIndexingStrategy
{
    // Other fields defined in previous examples
    // ...

    private readonly IWebPageQueryResultMapper webPageMapper;
    private readonly IContentQueryExecutor queryExecutor;

    public ExampleSearchIndexingStrategy(
        IWebPageQueryResultMapper webPageMapper,
        IContentQueryExecutor queryExecutor,
    )
    {
        this.webPageMapper = webPageMapper;
        this.queryExecutor = queryExecutor;
    }

    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        // Implementation detailed in previous examples, including GetPage<T> call
        // ...
    }

    public override FacetsConfig FacetsConfigFactory()
    {
        // Same as examples above
        // ...
    }

    private async Task<T?> GetPage<T>(Guid id, string channelName, string languageName, string contentTypeName)
        where T : IWebPageFieldsSource, new()
    {
        var query = new ContentItemQueryBuilder()
            .ForContentType(contentTypeName,
                config =>
                    config
                        .WithLinkedItems(4) // You could parameterize this if you want to optimize specific database queries
                        .ForWebsite(channelName)
                        .Where(where => where.WhereEquals(nameof(WebPageFields.WebPageItemGUID), id))
                        .TopN(1))
            .InLanguage(languageName);

        var result = await queryExecutor.GetWebPageResult(query, webPageMapper.Map<T>);

        return result.FirstOrDefault();
    }
}
```

## Keeping indexed related content up to date

If an indexed web page item has relationships to other web page items or reusable content items, and updates to those items should trigger
a reindex of the original web page item, you can override the `Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventWebPageItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)` or `Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)` methods which both return the items that should be indexed based on the incoming item being changed.

In our example an `ArticlePage` web page item has a `ArticlePageArticle` field which represents a reference to related reusable content items that contain the full article content. We include content from the reusable item in our indexed web page, so changes to the reusable item should result in the index being updated for the web page item.

Items returned from either `FindItemsToReindex` method are passed to `Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)` for indexing only if the index's configuration includes them. This means the same rules a full rebuild of the index uses:

- Web page items must match one of the index's channels, languages, included paths and the content types selected for that path.
- Reusable content items must match one of the index's included reusable content types and languages.

Other items are skipped, so a strategy shared by several indexes can return related items from any channel without them leaking into indexes that don't include them. Skipped items are not logged.

A strategy can be shared by several indexes, and `FindItemsToReindex` is called once for each index that uses it. `context.IndexName` tells you which index the call is for. Changed reusable content items have no website channel, so the example below loads the index configuration with `ILuceneConfigurationStorageService` and queries each of the index's channels. (`LuceneIndex.ChannelConfigurations` is internal, which is why the storage service is used.) You still don't need to check included paths or content types: the library filters the returned items as described above. `GetIndexDataOrNullAsync` may read from storage on each call, so cache the result if this is too slow for your site.

```csharp
public class ExampleSearchIndexingStrategy : DefaultLuceneIndexingStrategy
{
    // Other fields defined in previous examples
    // ...

    private readonly IWebPageQueryResultMapper webPageMapper;
    private readonly IContentQueryExecutor queryExecutor;
    private readonly ILuceneConfigurationStorageService configurationStorageService;

    public ExampleSearchIndexingStrategy(
        IWebPageQueryResultMapper webPageMapper,
        IContentQueryExecutor queryExecutor,
        ILuceneConfigurationStorageService configurationStorageService
    )
    {
        this.webPageMapper = webPageMapper;
        this.queryExecutor = queryExecutor;
        this.configurationStorageService = configurationStorageService;
    }

    public override async Task<Document?> MapToLuceneDocumentOrNull(IIndexEventItemModel item, LuceneDocumentMappingContext context, CancellationToken cancellationToken)
    {
        // Implementation detailed in previous examples, including GetPage<T> call
        // ...
    }

    public override async Task<IEnumerable<IIndexEventItemModel>> FindItemsToReindex(IndexEventReusableItemModel changedItem, LuceneReindexContext context, CancellationToken cancellationToken)
    {
        var reindexedItems = new List<IIndexEventItemModel>();

        if (!string.Equals(changedItem.ContentTypeName, Article.CONTENT_TYPE_NAME, StringComparison.OrdinalIgnoreCase))
        {
            return reindexedItems;
        }

        var indexConfig = await configurationStorageService.GetIndexDataOrNullAsync(context.IndexName);
        if (indexConfig is null)
        {
            return reindexedItems;
        }

        foreach (var channel in indexConfig.Channels)
        {
            var query = new ContentItemQueryBuilder()
                .ForContentType(ArticlePage.CONTENT_TYPE_NAME,
                    config =>
                        config
                            .ForWebsite(channel.WebsiteChannelName)

                            // Retrieves all ArticlePages that link to the Article through the ArticlePage.ArticlePageArticle field
                            .Linking(nameof(ArticlePage.ArticlePageArticle), new[] { changedItem.ItemID }))
                .InLanguage(changedItem.LanguageName);

            var pages = await queryExecutor.GetWebPageResult(query, webPageMapper.Map<ArticlePage>, cancellationToken: cancellationToken);

            foreach (var page in pages)
            {
                // This will be a IIndexEventItemModel passed to our MapToLuceneDocumentOrNull method above
                reindexedItems.Add(new IndexEventWebPageItemModel(
                    page.SystemFields.WebPageItemID,
                    page.SystemFields.WebPageItemGUID,
                    changedItem.LanguageName,
                    ArticlePage.CONTENT_TYPE_NAME,
                    page.SystemFields.WebPageItemName,
                    page.SystemFields.ContentItemIsSecured,
                    page.SystemFields.ContentItemContentTypeID,
                    page.SystemFields.ContentItemCommonDataContentLanguageID,
                    channel.WebsiteChannelName,
                    page.SystemFields.WebPageItemTreePath,
                    page.SystemFields.WebPageItemOrder,
                    page.SystemFields.WebPageItemParentID));
            }
        }

        return reindexedItems;
    }

    public override FacetsConfig FacetsConfigFactory()
    {
        // Same as examples above
        // ...
    }

    private async Task<T?> GetPage<T>(Guid id, string channelName, string languageName, string contentTypeName)
        where T : IWebPageFieldsSource, new()
    {
        // Same as examples above
        // ...
    }
}
```

Note that we are not preparing the Lucene `Document` in `FindItemsToReindex`, but instead are generating a collection of
additional items that will need reindexing based on the modification of a related `IIndexEventItemModel`.

Any change to an index's configuration (channels, paths, content types, languages or strategy) requires a rebuild of the index. Existing documents are not updated until then.

### Unpublished or deleted linked reusable items

Xperience by Kentico raises the content item unpublish and delete events after the database change, and there is no event before a content item is deleted. This affects pages that index content from linked reusable items (tested on Xperience by Kentico 31.10.0):

- **Reusable item unpublished** - a `Linking` query still finds the linking pages. The library queues every item returned from `FindItemsToReindex` for an unpublish event as a DELETE, so pages that are still published are removed from the index.
- **Reusable item deleted** (moved to the recycle bin or deleted permanently) - the reference is already gone, so a `Linking` query finds nothing and the linking pages keep the old data until the index is rebuilt.

Workarounds:

- **Unpublish** - inject `ILuceneTaskLogger` into the strategy. When the changed reusable item is no longer published (for example, a published-content query for its ID returns nothing), queue an UPDATE for each linking page yourself and return no related items:

  ```csharp
  foreach (var page in linkingPages)
  {
      taskLogger.LogIndexTask(new LuceneQueueItem(page, LuceneTaskType.UPDATE, context.IndexName));
  }

  return [];
  ```

  Don't also return the pages from `FindItemsToReindex`: their DELETE and your UPDATE can land in different processing batches, and the DELETE can win. Tasks logged directly are not filtered by the index configuration, so only queue pages the index includes.
- **Delete** - in `MapToLuceneDocumentOrNull`, store the IDs of linked reusable items in a document field (for example a `StringField` per ID). When a reusable item is deleted, search the index (for example with `ILuceneSearchService`) for documents that reference the deleted ID, and queue an UPDATE for the matching pages as above.

## Indexing web page content

See [Scraping web page content](Scraping-web-page-content.md)

## DI Registration

Finally, add this library to the application services, registering your custom `DefaultLuceneIndexingStrategy` and Lucene.

```csharp
// Program.cs

// Registers all services and uses default indexing behavior (no custom data will be indexed)
services.AddKenticoLucene();

// or

// Registers all services and enables custom indexing behavior
services.AddKenticoLucene(builder =>
    builder
        .RegisterStrategy<ExampleSearchIndexingStrategy>("ExampleStrategy"));
```

## Disable default indexing strategy

By default, the library includes a default indexing strategy. If you do not want the default strategy to appear in the Admin UI, you can disable it by setting the `IncludeDefaultStrategy` property to `false` when registering application services.

```csharp
// Program.cs

// Registers all services and disables the default indexing strategy
services.AddKenticoLucene(builder =>
{
    builder.IncludeDefaultStrategy = false;

    // Register custom strategies
    builder.RegisterStrategy<ExampleSearchIndexingStrategy>("ExampleStrategy");
});
```

With this configuration, the default indexing strategy will no longer be available in the Admin UI, and only the strategies you explicitly register will appear.