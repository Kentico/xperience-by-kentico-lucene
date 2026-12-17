using Amazon.S3;

using CMS.Core;
using CMS.IO;
using CMS.Tests;

using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Microsoft.Extensions.Hosting;

using Testcontainers.Azurite;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;

using AccountInfo = Kentico.Xperience.AzureStorage.AccountInfo;
using AmazonStorageProvider = Kentico.Xperience.AmazonStorage.AmazonStorageProvider;
using AzureStorageProvider = Kentico.Xperience.AzureStorage.AzureStorageProvider;
using CmsDirectory = CMS.IO.Directory;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Base for fixtures that run against a storage kind: local storage, Kentico's Azure Blob provider backed by Azurite,
/// or Kentico's Amazon S3 provider backed by S3Mock (emulators started with Testcontainers; needs Docker).
/// </summary>
/// <remarks>The storage setup follows <see cref="GenerationStorageStrategyStorageTests"/>; see its remarks.</remarks>
public abstract class StorageFixtureBase : UnitTests
{
    private const string AzuriteImage = "mcr.microsoft.com/azure-storage/azurite:3.37.0";
    private const string S3MockImage = "adobe/s3mock:5.2.3";
    private const ushort S3MockPort = 9090;
    private const string S3EndpointVariable = "AWS_ENDPOINT_URL_S3";
    // S3Mock accepts any credentials
    private const string S3AccessKeyId = "test";
    private const string S3AccessKey = "test";
    private const string S3Bucket = "lucene-pipeline-tests";

    private AzuriteContainer? azurite;
    private IContainer? s3Mock;
    private string? s3Endpoint;


    protected StorageFixtureBase(StorageKind storageKind, string rootName)
    {
        StorageKind = storageKind;
        // Short: Kentico's Azure provider rejects folder paths over 247 characters, and the trash adds a GUID.
        StorageRoot = $"App_Data/{rootName}{storageKind}";
    }


    protected StorageKind StorageKind { get; }

    protected string StorageRoot { get; }


    protected override void RegisterTestServices()
    {
        base.RegisterTestServices();
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());

        // Resolved by web farm tasks created with their parameterless constructors.
        Service.Use<IEventLogService>(Substitute.For<IEventLogService>());
        Service.Use<ILuceneIndexService>(Substitute.For<ILuceneIndexService>());
        Service.Use<ILuceneIndexManager>(Substitute.For<ILuceneIndexManager>());
        Service.Use<ILuceneTaskProcessor>(Substitute.For<ILuceneTaskProcessor>());
        Service.Use<LuceneIndexSearcherProvider>(new LuceneIndexSearcherProvider());
    }


    [OneTimeSetUp]
    public async Task StartStorage()
    {
        if (StorageKind == StorageKind.Azure)
        {
            azurite = new AzuriteBuilder(AzuriteImage)
                .WithCommand("--skipApiVersionCheck", "--loose")
                .Build();
            await azurite.StartAsync();
        }
        else if (StorageKind == StorageKind.S3)
        {
            s3Mock = new ContainerBuilder(S3MockImage)
                .WithPortBinding(S3MockPort, true)
                .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(S3MockPort).ForPath("/")))
                .Build();
            await s3Mock.StartAsync();

            // An IP host: the AWS SDK addresses buckets by path for IP endpoints, by subdomain for host names.
            string host = s3Mock.Hostname == "localhost" ? "127.0.0.1" : s3Mock.Hostname;
            s3Endpoint = $"http://{host}:{s3Mock.GetMappedPublicPort(S3MockPort)}";

            var config = new AmazonS3Config { ServiceURL = s3Endpoint, ForcePathStyle = true };
            using var s3Client = new AmazonS3Client(S3AccessKeyId, S3AccessKey, config);
            await s3Client.PutBucketAsync(S3Bucket);

            // Before the provider creates its client: see the remarks of GenerationStorageStrategyStorageTests
            Environment.SetEnvironmentVariable(S3EndpointVariable, s3Endpoint);
        }
    }


    [OneTimeTearDown]
    public async Task StopStorage()
    {
        if (azurite is not null)
        {
            await azurite.DisposeAsync();
        }

        if (s3Mock is not null)
        {
            Environment.SetEnvironmentVariable(S3EndpointVariable, null);
            await s3Mock.DisposeAsync();
        }
    }


    /// <summary>
    /// Maps <see cref="StorageRoot"/> to the fixture's storage provider. <see cref="UnitTests"/> resets static state
    /// between tests, so call it in each test's set up.
    /// </summary>
    /// <param name="localAsShared">For local storage, map the folder to a file system provider registered as shared
    /// (a network share used by several servers) instead of leaving it unmapped.</param>
    protected void MapStorage(bool localAsShared = false)
    {
        if (azurite is not null)
        {
            var account = AccountInfo.CurrentAccount;
            account.AccountName = AzuriteBuilder.AccountName;
            account.SharedKey = AzuriteBuilder.AccountKey;
            account.BlobEndpoint = azurite.GetBlobEndpoint();
            StorageHelper.MapStoragePath($"~/{StorageRoot}", AzureStorageProvider.Create());
        }
        else if (s3Mock is not null)
        {
            var appSettings = Service.Resolve<IAppSettingsService>();
            appSettings["CMSAmazonRestApiEndPoint"] = s3Endpoint;
            appSettings["CMSAmazonAccessKeyID"] = S3AccessKeyId;
            appSettings["CMSAmazonAccessKey"] = S3AccessKey;
            appSettings["CMSAmazonBucketName"] = S3Bucket;
            StorageHelper.MapStoragePath($"~/{StorageRoot}", AmazonStorageProvider.Create());
        }
        else if (localAsShared)
        {
            StorageHelper.MapStoragePath($"~/{StorageRoot}", StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true));
        }
    }


    /// <summary>
    /// Gets a new folder under <see cref="StorageRoot"/> for one test.
    /// </summary>
    protected string NewTestRoot() => $"{StorageRoot}/{Guid.NewGuid().ToString("N")[..8]}";


    protected static void DeleteFolder(string path)
    {
        try
        {
            if (CmsDirectory.Exists(path))
            {
                CmsDirectory.Delete(path, true);
            }
        }
        catch (IOException)
        {
            // best effort
        }
    }
}
