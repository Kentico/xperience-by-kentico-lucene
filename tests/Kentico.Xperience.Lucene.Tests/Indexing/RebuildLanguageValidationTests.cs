using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Helpers;
using CMS.Helpers.Caching.Abstractions;
using CMS.Tests;

using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

[TestFixture]
public class RebuildLanguageValidationTests : UnitTests
{
    private const string IndexName = "LanguageValidationIndex";

    private ILuceneIndexService indexService = null!;
    private IWebFarmService webFarmService = null!;
    private IContentQueryExecutor executor = null!;


    protected override void RegisterTestServices()
    {
        base.RegisterTestServices();
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());

        // Resolved by ResetIndexWebFarmTask, which a rebuild on local storage creates.
        Service.Use<IEventLogService>(Substitute.For<IEventLogService>());
        Service.Use<ILuceneIndexService>(Substitute.For<ILuceneIndexService>());
        Service.Use<ILuceneIndexManager>(Substitute.For<ILuceneIndexManager>());
        Service.Use<LuceneIndexSearcherProvider>(new LuceneIndexSearcherProvider());
    }


    [SetUp]
    public void SetUp()
    {
        indexService = Substitute.For<ILuceneIndexService>();
        webFarmService = Substitute.For<IWebFarmService>();
        executor = Substitute.For<IContentQueryExecutor>();

        // Registers the class structure so ContentLanguageInfo objects can be created without a database.
        Fake<ContentLanguageInfo>();
    }


    [TestCase("en-GB")]
    [TestCase("missing")]
    public async Task Rebuild_WithUnknownLanguage_ThrowsAndDoesNotResetIndex(string unknownLanguage)
    {
        var client = CreateClient(CreateIndex("en", unknownLanguage), existingLanguages: ["en", "cz"]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.Rebuild(IndexName, CancellationToken.None));

        Assert.Multiple(() =>
        {
            Assert.That(exception!.Message, Does.Contain(IndexName));
            Assert.That(exception.Message, Does.Contain($"These languages don't exist: '{unknownLanguage}'."));
            indexService.DidNotReceive().ResetIndex(Arg.Any<LuceneIndex>());
            webFarmService.DidNotReceive().CreateTask(Arg.Any<WebFarmTaskBase>());
            Assert.That(executor.ReceivedCalls(), Is.Empty);
        });
    }


    [Test]
    public async Task Rebuild_WithSeveralUnknownLanguages_NamesEachOne()
    {
        var client = CreateClient(CreateIndex("en-GB", "en", "cs-CZ"), existingLanguages: ["en", "cz"]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.Rebuild(IndexName, CancellationToken.None));

        Assert.That(exception!.Message, Does.Contain("'en-GB', 'cs-CZ'"));
    }


    [TestCase("en")]
    [TestCase("EN")]
    public async Task Rebuild_WithExistingLanguages_ResetsIndex(string language)
    {
        var client = CreateClient(CreateIndex(language, "cz"), existingLanguages: ["en", "cz"]);

        await Assert.DoesNotThrowAsync(() => client.Rebuild(IndexName, CancellationToken.None));

        indexService.Received(1).ResetIndex(Arg.Is<LuceneIndex>(i => i.IndexName == IndexName));
    }


    [Test]
    public async Task Rebuild_WhenCancelled_DoesNotResetIndex()
    {
        var client = CreateClient(CreateIndex("en"), existingLanguages: ["en"]);

        await Assert.ThatAsync(() => client.Rebuild(IndexName, new CancellationToken(canceled: true)),
            Throws.InstanceOf<OperationCanceledException>());

        Assert.Multiple(() =>
        {
            indexService.DidNotReceive().ResetIndex(Arg.Any<LuceneIndex>());
            webFarmService.DidNotReceive().CreateTask(Arg.Any<WebFarmTaskBase>());
        });
    }


    private static LuceneIndex CreateIndex(params string[] languageNames) => new(
        new LuceneIndexModel
        {
            IndexName = IndexName,
            LanguageNames = [.. languageNames],
            Channels = [],
            ReusableContentTypeNames = [],
        },
        [],
        [],
        LuceneVersion.LUCENE_48);


    private DefaultLuceneClient CreateClient(LuceneIndex index, string[] existingLanguages)
    {
        var indexManager = Substitute.For<ILuceneIndexManager>();
        indexManager.GetRequiredIndex(IndexName).Returns(index);

        IEnumerable<ContentLanguageInfo> languages = existingLanguages
            .Select(name => new ContentLanguageInfo { ContentLanguageName = name })
            .ToList();

        var cache = Substitute.For<IProgressiveCache>();
        cache.LoadAsync(Arg.Any<Func<CacheSettings, Task<IEnumerable<ContentLanguageInfo>>>>(), Arg.Any<CacheSettings>())
            .Returns(Task.FromResult(languages));

        return new DefaultLuceneClient(
            Substitute.For<ICacheAccessor>(),
            indexService,
            Substitute.For<ILuceneSearchService>(),
            Substitute.For<IServiceProvider>(),
            Substitute.For<IEventLogService>(),
            indexManager,
            webFarmService,
            new LuceneSearchCacheInvalidator(new LuceneIndexSearcherProvider(), webFarmService),
            new LuceneIndexedItemEnumerator(
                executor,
                Substitute.For<IInfoProvider<ContentLanguageInfo>>(),
                cache,
                Options.Create(new LuceneSearchOptions())),
            new LuceneRebuildTracker())
        {
            // The queue worker needs the application's services; these tests check the reset only.
            EnqueueItem = _ => { }
        };
    }
}
