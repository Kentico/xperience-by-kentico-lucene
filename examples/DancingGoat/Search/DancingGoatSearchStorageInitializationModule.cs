#nullable enable

using System;

using CMS;
using CMS.Core;
using CMS.DataEngine;
using CMS.IO;

using DancingGoat.Search;

using Kentico.Xperience.AmazonStorage;
using Kentico.Xperience.AzureStorage;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: RegisterModule(typeof(DancingGoatSearchStorageInitializationModule))]

namespace DancingGoat.Search;

/// <summary>
/// Stores the Lucene indexes where <c>DancingGoatSearch:Storage</c> says: <c>Local</c> (default, the local file
/// system), <c>Azure</c> (Azure Blob storage) or <c>S3</c> (Amazon S3).
/// </summary>
/// <remarks>
/// Deployments keep indexes in shared storage, whose Kentico providers behave differently from the local file
/// system. These modes let the end-to-end tests run against emulators: <c>appsettings.Development.json</c> and
/// <c>appsettings.CI.json</c> point the <c>CMSAzure*</c> settings at Azurite's development account and the
/// <c>CMSAmazon*</c> settings at Adobe S3Mock on port 9090.
/// </remarks>
internal sealed class DancingGoatSearchStorageInitializationModule : Module
{
    private const string LUCENE_STORAGE_PATH = "~/App_Data/LuceneSearch";
    private const string STORAGE_KEY = "DancingGoatSearch:Storage";
    private const string AMAZON_ENDPOINT_KEY = "CMSAmazonRestApiEndPoint";
    private const string AWS_S3_ENDPOINT_VARIABLE = "AWS_ENDPOINT_URL_S3";

    public DancingGoatSearchStorageInitializationModule()
        : base(nameof(DancingGoatSearchStorageInitializationModule))
    {
    }

    protected override void OnInit(ModuleInitParameters parameters)
    {
        base.OnInit(parameters);

        var configuration = parameters.Services.GetRequiredService<IConfiguration>();
        string? storage = configuration[STORAGE_KEY];

        if (string.Equals(storage, "Azure", StringComparison.OrdinalIgnoreCase))
        {
            StorageHelper.MapStoragePath(LUCENE_STORAGE_PATH, AzureStorageProvider.Create());
        }
        else if (string.Equals(storage, "S3", StringComparison.OrdinalIgnoreCase))
        {
            UseCustomAmazonEndpoint(configuration[AMAZON_ENDPOINT_KEY]);
            StorageHelper.MapStoragePath(LUCENE_STORAGE_PATH, AmazonStorageProvider.Create());
        }
    }

    /// <summary>
    /// Keeps every S3 request on a custom endpoint, such as an emulator. Not needed for Amazon S3 itself.
    /// </summary>
    /// <remarks>
    /// Kentico's Amazon provider sends only its bucket region lookup to <c>CMSAmazonRestApiEndPoint</c>, then sets
    /// the client's region, which clears the AWS SDK's service URL. The SDK then falls back to the
    /// <c>AWS_ENDPOINT_URL_S3</c> environment variable.
    /// </remarks>
    private static void UseCustomAmazonEndpoint(string? endpoint)
    {
        if (!string.IsNullOrEmpty(endpoint)
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(AWS_S3_ENDPOINT_VARIABLE)))
        {
            Environment.SetEnvironmentVariable(AWS_S3_ENDPOINT_VARIABLE, endpoint);
        }
    }
}
