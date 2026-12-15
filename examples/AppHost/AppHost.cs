using Microsoft.Extensions.Configuration;

// Runs DancingGoat and its admin client for local development: `aspire run` from the repository root.
//
// SQL Server ("Sql:UseExistingServer" in appsettings.json, AppHost user secrets, or environment):
//   true  (default) DancingGoat uses its connection string from user secrets
//                   (scripts/Initialize-Database.ps1 or the setup-local skill)
//   false           a persistent Azure SQL Database container; the database is created on first run
//
// Mailpit ("Mail:UseExistingServer", same sources):
//   true  (default) DancingGoat uses the machine-wide Mailpit at localhost:1025
//   false           a Mailpit container for this run
//
// Lucene index storage ("Storage:Index", same sources; sets DancingGoatSearch:Storage):
//   Local (default) indexes stay on the local file system in App_Data/LuceneSearch
//   Azure           an Azurite container; DancingGoat maps App_Data/LuceneSearch to Azure Blob storage,
//                   as SaaS deployments do
//   S3              an Adobe S3Mock container; DancingGoat maps App_Data/LuceneSearch to Amazon S3

var builder = DistributedApplication.CreateBuilder(args);

var repositoryRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

var dancingGoat = builder.AddDotnetProject("dancinggoat", Path.Combine(repositoryRoot, "examples", "DancingGoat", "DancingGoat.csproj"))
    .WithUrls(context =>
    {
        // HTTPS when DancingGoat's launch profile has an https URL (see "HTTPS" in docs/Contributing-Setup.md)
        if ((context.Urls.FirstOrDefault(url => url.Endpoint?.EndpointName == "https")
            ?? context.Urls.FirstOrDefault(url => url.Endpoint?.EndpointName == "http")) is { } site)
        {
            site.DisplayText = "Live site";
            context.Urls.Add(new() { Url = $"{site.Url.TrimEnd('/')}/admin", DisplayText = "Administration", Endpoint = site.Endpoint });
        }
    });

if (builder.Configuration.GetValue("Mail:UseExistingServer", true))
{
    builder.AddExternalService("mailpit", "http://localhost:8025")
        .WithHttpHealthCheck("/");
}
else
{
    var mailpit = builder.AddMailPit("mailpit");

    dancingGoat
        .WithEnvironment("SmtpOptions__Server__Host", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Host))
        .WithEnvironment("SmtpOptions__Server__Port", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
        .WaitFor(mailpit);
}

// Account settings come from DancingGoat's appsettings.Development.json; only the endpoints change,
// because Aspire assigns the emulators' ports
var indexStorage = builder.Configuration.GetValue("Storage:Index", "Local");
if (string.Equals(indexStorage, "Azure", StringComparison.OrdinalIgnoreCase))
{
    const string azuriteAccountName = "devstoreaccount1";

    var storage = builder.AddAzureStorage("storage").RunAsEmulator();
    var blobEndpoint = storage.GetEndpoint("blob");

    dancingGoat
        .WithEnvironment("DancingGoatSearch__Storage", "Azure")
        .WithEnvironment("CMSAzureBlobEndPoint", ReferenceExpression.Create($"{blobEndpoint.Property(EndpointProperty.Url)}/{azuriteAccountName}"))
        .WaitFor(storage);
}
else if (string.Equals(indexStorage, "S3", StringComparison.OrdinalIgnoreCase))
{
    // Same image and bucket as CI (.github/workflows/ci.yml)
    var s3Mock = builder.AddContainer("s3mock", "adobe/s3mock", "5.2.3")
        .WithHttpEndpoint(targetPort: 9090)
        .WithEnvironment("COM_ADOBE_TESTING_S3MOCK_STORE_INITIAL_BUCKETS", "lucene")
        .WithHttpHealthCheck("/");
    var s3Endpoint = s3Mock.GetEndpoint("http");

    // An IP host: the AWS SDK addresses buckets by path for IP endpoints, by subdomain for host names
    dancingGoat
        .WithEnvironment("DancingGoatSearch__Storage", "S3")
        .WithEnvironment("CMSAmazonRestApiEndPoint", ReferenceExpression.Create($"http://127.0.0.1:{s3Endpoint.Property(EndpointProperty.Port)}"))
        .WaitFor(s3Mock);
}

if (!builder.Configuration.GetValue("Sql:UseExistingServer", true))
{
    const string databaseName = "xperience-by-kentico-lucene";

    // The Azure SQL Database container (public preview) in place of the default SQL Server image: Xperience
    // SaaS runs on Azure SQL Database. Only a :latest tag is published.
    var sql = builder.AddSqlServer("sql")
        .WithImage("mssql/azure-sql-db-server", "latest")
        .WithDataVolume()
        .WithLifetime(ContainerLifetime.Persistent);

    var server = ReferenceExpression.Create($"{sql.Resource.PrimaryEndpoint.Property(EndpointProperty.IPV4Host)},{sql.Resource.PrimaryEndpoint.Property(EndpointProperty.Port)}");

    var databaseInit = builder.AddExecutable("database-init", "pwsh", repositoryRoot)
        .WithArgs(context =>
        {
            context.Args.Add("-NoProfile");
            context.Args.Add("-File");
            context.Args.Add(Path.Combine("scripts", "Initialize-Database.ps1"));
            context.Args.Add("-IfNotReady");
            context.Args.Add("-SaveTo");
            context.Args.Add("Salt");
            context.Args.Add("-ServerName");
            context.Args.Add(server);
            context.Args.Add("-DatabaseName");
            context.Args.Add(databaseName);
            context.Args.Add("-Username");
            context.Args.Add("sa");

            if (builder.Configuration["XPERIENCE_LICENSE_FILE"] is { Length: > 0 } licenseFile)
            {
                context.Args.Add("-LicenseFile");
                context.Args.Add(licenseFile);
            }
        })
        .WithEnvironment("XPERIENCE_SQL_PASSWORD", sql.Resource.PasswordParameter)
        .WaitFor(sql);

    dancingGoat
        .WithEnvironment("ConnectionStrings__CMSConnectionString", ReferenceExpression.Create(
            $"Data Source={server};Initial Catalog={databaseName};User ID=sa;Password={sql.Resource.PasswordParameter};TrustServerCertificate=True;Encrypt=False"))
        .WaitForCompletion(databaseInit);
}

// Admin client webpack dev server (DancingGoat's Development settings use Proxy mode). Its port and
// scheme are the Proxy entry's in DancingGoat's appsettings.Development.json: "Port" (webpack.config.js
// devServer.port matches) and "UseSSL" (true: HTTPS with the ASP.NET Core dev certificate, through
// ADMIN_CLIENT_HTTPS; needed when DancingGoat runs over HTTPS).
var adminClientSettings = new ConfigurationBuilder()
    .AddJsonFile(Path.Combine(repositoryRoot, "examples", "DancingGoat", "appsettings.Development.json"))
    .Build()
    .GetSection("CMSAdminClientModuleSettings")
    .GetSection("kentico-xperience-integrations-lucene-admin");
var adminClientPort = adminClientSettings.GetValue<int>("Port");
var adminClientHttps = adminClientSettings.GetValue<bool>("UseSSL");

var adminClient = builder.AddJavaScriptApp("admin-client", Path.Combine(repositoryRoot, "src", "Kentico.Xperience.Lucene.Admin", "Client"), "start")
    .WithNpm(install: true)
    .WithEnvironment("ADMIN_CLIENT_HTTPS", adminClientHttps ? "true" : "false");

// webpack-dev-server owns the port, so no Aspire proxy. It serves /entry.js once the bundle is built.
// The HTTPS health check needs the trusted dev certificate (dotnet dev-certs https --trust).
adminClient = adminClientHttps
    ? adminClient.WithHttpsEndpoint(port: adminClientPort, isProxied: false).WithHttpHealthCheck("/entry.js", endpointName: "https")
    : adminClient.WithHttpEndpoint(port: adminClientPort, isProxied: false).WithHttpHealthCheck("/entry.js");

dancingGoat.WaitFor(adminClient);

builder.Build().Run();
