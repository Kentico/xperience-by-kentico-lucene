using CMS;
using CMS.Base;
using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Websites;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Scaling;

using Microsoft.Extensions.DependencyInjection;

[assembly: RegisterModule(typeof(LuceneSearchModule))]

namespace Kentico.Xperience.Lucene.Core;

/// <summary>
/// Initializes page event handlers, and ensures the thread queue workers for processing Lucene tasks.
/// </summary>
internal class LuceneSearchModule : Module
{
    private ILuceneTaskLogger luceneTaskLogger = null!;
    private IAppSettingsService appSettingsService = null!;
    private IConversionService conversionService = null!;
    private IWebFarmService webFarmService = null!;
    private LuceneModuleInstaller installer = null!;
    private LuceneSearchOptions luceneSearchOptions = null!;
    private ILuceneIndexManager indexManager = null!;
    private IEventLogService eventLogService = null!;

    private const string APP_SETTINGS_KEY_INDEXING_DISABLED = "CMSLuceneSearchDisableIndexing";

    private bool IndexingDisabled
    {
        get
        {
            if (appSettingsService[APP_SETTINGS_KEY_INDEXING_DISABLED] is string value1)
            {
                return conversionService.GetBoolean(value1, false);
            }

            return false;
        }
    }


    /// <inheritdoc/>
    public LuceneSearchModule() : base(nameof(LuceneSearchModule))
    {
    }


    /// <inheritdoc/>
    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);

        var services = parameters.Services;

        installer = services.GetRequiredService<LuceneModuleInstaller>();

        ApplicationEvents.Initialized.Execute += InitializeModule;
        ApplicationEvents.Initialized.Execute += RegisterLuceneWebFarmTasks;
        ApplicationEvents.Initialized.Execute += WarnAboutInterruptedRebuilds;

        luceneTaskLogger = services.GetRequiredService<ILuceneTaskLogger>();
        appSettingsService = services.GetRequiredService<IAppSettingsService>();
        conversionService = services.GetRequiredService<IConversionService>();
        webFarmService = services.GetRequiredService<IWebFarmService>();
        indexManager = services.GetRequiredService<ILuceneIndexManager>();
        eventLogService = services.GetRequiredService<IEventLogService>();

        luceneSearchOptions = new LuceneSearchOptions
        {
            IncludeSecuredItems = conversionService.GetBoolean(
                appSettingsService[$"{LuceneSearchOptions.CMS_LUCENE_SEARCH_SECTION_NAME}:{nameof(LuceneSearchOptions.IncludeSecuredItems)}"],
                false
            )
        };

        WebPageEvents.UpdateSecuritySettings.After += HandleEvent;
        WebPageEvents.Publish.Execute += HandleEvent;
        WebPageEvents.Delete.Execute += HandleEvent;
        WebPageEvents.Unpublish.Execute += HandleEvent;
        ContentItemEvents.Publish.Execute += HandleContentItemEvent;
        ContentItemEvents.Delete.Execute += HandleContentItemEvent;
        ContentItemEvents.Unpublish.Execute += HandleContentItemEvent;

        RequestEvents.RunEndRequestTasks.Execute += (sender, eventArgs) => LuceneQueueWorker.Current.EnsureRunningThread();
    }

    private void HandleEvent(object? sender, UpdateWebPageSecuritySettingsEventsArgs e)
    {
        if (IndexingDisabled)
        {
            return;
        }

        var indexedItemModel = new IndexEventUpdateSecuritySettingsModel(
            e.ID,
            e.Guid,
            e.ContentTypeName,
            e.Name,
            e.IsSecured,
            e.ContentTypeID,
            e.WebsiteChannelName,
            e.TreePath,
            e.ParentID,
            e.Order
        );

        luceneTaskLogger?.HandleSecurityChangeEvent(indexedItemModel, e.CurrentHandler.Name).GetAwaiter().GetResult();
    }


    /// <summary>
    /// Called when a page is published. Logs an Lucene task to be processed later.
    /// </summary>
    private void HandleEvent(object? sender, CMSEventArgs e)
    {
        if (IndexingDisabled
            || e is not WebPageEventArgsBase publishedEvent
            || (publishedEvent.IsSecured && !luceneSearchOptions.IncludeSecuredItems)
        )
        {
            return;
        }

        var indexedItemModel = new IndexEventWebPageItemModel(
            publishedEvent.ID,
            publishedEvent.Guid,
            publishedEvent.ContentLanguageName,
            publishedEvent.ContentTypeName,
            publishedEvent.Name,
            publishedEvent.IsSecured,
            publishedEvent.ContentTypeID,
            publishedEvent.ContentLanguageID,
            publishedEvent.WebsiteChannelName,
            publishedEvent.TreePath,
            publishedEvent.ParentID,
            publishedEvent.Order)
        { };

        luceneTaskLogger?.HandleEvent(indexedItemModel, e.CurrentHandler.Name).GetAwaiter().GetResult();
    }


    private void HandleContentItemEvent(object? sender, CMSEventArgs e)
    {
        if (IndexingDisabled
            || e is not ContentItemEventArgsBase publishedEvent
            || (publishedEvent.IsSecured && !luceneSearchOptions.IncludeSecuredItems)
        )
        {
            return;
        }

        var indexedContentItemModel = new IndexEventReusableItemModel(
            publishedEvent.ID,
            publishedEvent.Guid,
            publishedEvent.ContentLanguageName,
            publishedEvent.ContentTypeName,
            publishedEvent.Name,
            publishedEvent.IsSecured,
            publishedEvent.ContentTypeID,
            publishedEvent.ContentLanguageID
        );

        luceneTaskLogger?.HandleReusableItemEvent(indexedContentItemModel, e.CurrentHandler.Name).GetAwaiter().GetResult();
    }

    private void InitializeModule(object? sender, EventArgs e) =>
       installer.Install();

    /// <summary>
    /// Logs a warning for each index whose last rebuild did not finish: its rebuild id file sits next to an
    /// unpublished generation. The rebuild queue is kept in memory, so a restart loses it.
    /// </summary>
    private void WarnAboutInterruptedRebuilds(object? sender, EventArgs e)
    {
        try
        {
            foreach (var index in indexManager.GetAllIndices())
            {
                if (LuceneRebuildIdFile.IsRebuildInterrupted(index.StorageContext))
                {
                    eventLogService.LogWarning("Kentico.Xperience.Lucene", "INDEX_REBUILD_INTERRUPTED",
                        $"The last rebuild of index [{index.IndexName}] was not published: the application probably restarted while it ran, or every item failed. Search serves the previously published index. Rebuild the index again.");
                }
            }
        }
        catch (Exception ex)
        {
            eventLogService.LogException("Kentico.Xperience.Lucene", "INDEX_REBUILD_INTERRUPTED", ex,
                "Could not check the indexes for interrupted rebuilds.");
        }
    }

    private void RegisterLuceneWebFarmTasks(object? sender, EventArgs e)
    {
        webFarmService.RegisterTask<DeleteIndexWebFarmTask>();
        webFarmService.RegisterTask<ProcessLuceneTasksWebFarmTask>();
        webFarmService.RegisterTask<ResetIndexWebFarmTask>();
        webFarmService.RegisterTask<InvalidateSearchIndexWebFarmTask>();
    }
}
