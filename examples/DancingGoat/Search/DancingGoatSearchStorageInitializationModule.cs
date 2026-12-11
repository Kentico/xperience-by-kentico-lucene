#nullable enable

using CMS;
using CMS.Core;
using CMS.DataEngine;
using CMS.IO;

using DancingGoat.Search;

using Kentico.Xperience.AzureStorage;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: RegisterModule(typeof(DancingGoatSearchStorageInitializationModule))]

namespace DancingGoat.Search;

/// <summary>
/// Stores the Lucene indexes in Azure Blob storage when <c>DancingGoatSearch:UseAzureStorage</c> is <see langword="true"/>.
/// Local file system storage stays the default.
/// </summary>
/// <remarks>
/// SaaS deployments keep indexes in Azure Blob storage, whose Kentico provider behaves differently from the local
/// file system. This mode lets the end-to-end tests run against Azurite. The account comes from the
/// <c>CMSAzureAccountName</c>, <c>CMSAzureSharedKey</c> and <c>CMSAzureBlobEndPoint</c> settings, which
/// <c>appsettings.Development.json</c> and <c>appsettings.CI.json</c> point at Azurite's development account.
/// </remarks>
internal sealed class DancingGoatSearchStorageInitializationModule : Module
{
    private const string LUCENE_STORAGE_PATH = "~/App_Data/LuceneSearch";
    private const string USE_AZURE_STORAGE_KEY = "DancingGoatSearch:UseAzureStorage";

    public DancingGoatSearchStorageInitializationModule()
        : base(nameof(DancingGoatSearchStorageInitializationModule))
    {
    }

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);

        var configuration = parameters.Services.GetRequiredService<IConfiguration>();
        if (configuration.GetValue<bool>(USE_AZURE_STORAGE_KEY))
        {
            StorageHelper.MapStoragePath(LUCENE_STORAGE_PATH, AzureStorageProvider.Create());
        }
    }
}
