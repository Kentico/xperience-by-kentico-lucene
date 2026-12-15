using CMS.ContentEngine;
using CMS.Core;
using CMS.DataEngine;
using CMS.Tests;
using CMS.Websites;
using CMS.Websites.Internal;

using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

[TestFixture]
public class DefaultLuceneTaskLoggerTests : IsolatedContainerUnitTests
{
    protected override void RegisterTestServices()
    {
        Service.Use<IEventLogService>(Substitute.For<IEventLogService>());
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task RelatedItems_AreQueuedOnlyForMatchingIndexes(bool reusableEvent)
    {
        var indexA = CreateIndex("IndexA", "ChannelA", "TypeA");
        var indexB = CreateIndex("IndexB", "ChannelB", "TypeB");
        var manager = Substitute.For<ILuceneIndexManager>();
        manager.GetAllIndices().Returns([indexA, indexB]);

        var pageA = Page("ChannelA");
        var pageB = Page("ChannelB");
        var wrongPath = Page("ChannelA");
        wrongPath.WebPageItemTreePath = "/other";
        var wrongLanguage = Page("ChannelB");
        wrongLanguage.LanguageName = "fr";
        var reusableA = Reusable("TypeA");
        var reusableB = Reusable("TypeB");
        var unrelated = Reusable("Other");
        IIndexEventItemModel[] related = [pageA, pageB, wrongPath, wrongLanguage, reusableA, reusableB, unrelated];

        var strategy = Substitute.For<ILuceneIndexingStrategy>();
        strategy.FindItemsToReindex(Arg.Any<IndexEventReusableItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        strategy.FindItemsToReindex(Arg.Any<IndexEventWebPageItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(DefaultLuceneIndexingStrategy)).Returns(strategy);
        var logger = new RecordingTaskLogger(services, manager);

        if (reusableEvent)
        {
            await logger.HandleReusableItemEvent(Reusable("Author"), ContentItemEvents.Publish.Name);
        }
        else
        {
            await logger.HandleEvent(Page("Shared"), WebPageEvents.Publish.Name);
        }

        Assert.Multiple(() =>
        {
            Assert.That(logger.Tasks.Where(t => t.IndexName == "IndexA").Select(t => t.ItemToIndex), Is.EquivalentTo(new IIndexEventItemModel[] { pageA, reusableA }));
            Assert.That(logger.Tasks.Where(t => t.IndexName == "IndexB").Select(t => t.ItemToIndex), Is.EquivalentTo(new IIndexEventItemModel[] { pageB, reusableB }));
            Assert.That(logger.Tasks.Select(t => t.TaskType), Is.All.EqualTo(LuceneTaskType.UPDATE));
            manager.DidNotReceive().GetIndex(Arg.Any<string>());
        });
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task DeleteEvent_StillQueuesChangedItemAndMatchingRelatedItems(bool reusableEvent)
    {
        var index = CreateIndex("IndexA", "ChannelA", "TypeA");
        var manager = Substitute.For<ILuceneIndexManager>();
        manager.GetAllIndices().Returns([index]);
        var matching = Page("ChannelA");
        var excluded = Page("ChannelB");
        IIndexEventItemModel[] related = [matching, excluded];
        var strategy = Substitute.For<ILuceneIndexingStrategy>();
        strategy.FindItemsToReindex(Arg.Any<IndexEventReusableItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        strategy.FindItemsToReindex(Arg.Any<IndexEventWebPageItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(DefaultLuceneIndexingStrategy)).Returns(strategy);
        var logger = new RecordingTaskLogger(services, manager);
        IIndexEventItemModel changed;

        if (reusableEvent)
        {
            var item = Reusable("Author");
            changed = item;
            await logger.HandleReusableItemEvent(item, ContentItemEvents.Delete.Name);
        }
        else
        {
            var item = Page("Shared");
            changed = item;
            await logger.HandleEvent(item, WebPageEvents.Delete.Name);
        }

        Assert.Multiple(() =>
        {
            Assert.That(logger.Tasks.Select(t => t.ItemToIndex), Is.EquivalentTo(new[] { changed, matching }));
            Assert.That(logger.Tasks.Select(t => t.TaskType), Is.All.EqualTo(LuceneTaskType.DELETE));
            manager.DidNotReceive().GetIndex(Arg.Any<string>());
        });
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task RelatedItems_MatchConfigurationIgnoringCase(bool reusableEvent)
    {
        var index = CreateIndex("IndexA", "ChannelA", "TypeA");
        var manager = Substitute.For<ILuceneIndexManager>();
        manager.GetAllIndices().Returns([index]);

        var page = Page("CHANNELA");
        page.LanguageName = "EN";
        page.ContentTypeName = "POST";
        page.WebPageItemTreePath = "/POSTS";
        var reusable = Reusable("typea");
        reusable.LanguageName = "EN";
        var otherLanguage = Page("channela");
        otherLanguage.LanguageName = "FR";
        IIndexEventItemModel[] related = [page, reusable, otherLanguage];

        var strategy = Substitute.For<ILuceneIndexingStrategy>();
        strategy.FindItemsToReindex(Arg.Any<IndexEventReusableItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        strategy.FindItemsToReindex(Arg.Any<IndexEventWebPageItemModel>(), Arg.Any<LuceneReindexContext>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>(related));
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(DefaultLuceneIndexingStrategy)).Returns(strategy);
        var logger = new RecordingTaskLogger(services, manager);

        if (reusableEvent)
        {
            await logger.HandleReusableItemEvent(Reusable("Author"), ContentItemEvents.Publish.Name);
        }
        else
        {
            await logger.HandleEvent(Page("Shared"), WebPageEvents.Publish.Name);
        }

        Assert.That(logger.Tasks.Select(t => t.ItemToIndex), Is.EquivalentTo(new IIndexEventItemModel[] { page, reusable }));
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task SharedStrategy_ReceivesIndexNameOfEachIndex(bool reusableEvent)
    {
        var indexA = CreateIndex("IndexA", "ChannelA", "TypeA");
        var indexB = CreateIndex("IndexB", "ChannelB", "TypeB");
        var manager = Substitute.For<ILuceneIndexManager>();
        manager.GetAllIndices().Returns([indexA, indexB]);
        manager.GetIndex("IndexA").Returns(indexA);
        manager.GetIndex("IndexB").Returns(indexB);
        var receivedIndexNames = new List<string>();
        var strategy = Substitute.For<ILuceneIndexingStrategy>();
        strategy.FindItemsToReindex(Arg.Any<IndexEventReusableItemModel>(), Arg.Do<LuceneReindexContext>(c => receivedIndexNames.Add(c.IndexName)), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>([]));
        strategy.FindItemsToReindex(Arg.Any<IndexEventWebPageItemModel>(), Arg.Do<LuceneReindexContext>(c => receivedIndexNames.Add(c.IndexName)), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IEnumerable<IIndexEventItemModel>>([]));
        var services = Substitute.For<IServiceProvider>();
        services.GetService(typeof(DefaultLuceneIndexingStrategy)).Returns(strategy);
        var logger = new RecordingTaskLogger(services, manager);

        if (reusableEvent)
        {
            await logger.HandleReusableItemEvent(Reusable("Author"), ContentItemEvents.Publish.Name);
        }
        else
        {
            await logger.HandleEvent(Page("Shared"), WebPageEvents.Publish.Name);
        }

        Assert.That(receivedIndexNames, Is.EqualTo(new[] { "IndexA", "IndexB" }));
    }

    private static LuceneIndex CreateIndex(string name, string channel, string reusableType)
    {
        LuceneIndexIncludedPath path = new("/posts")
        {
            ContentTypes = [new LuceneIndexContentType("Post", "Post", 0)]
        };
        return new LuceneIndex(new LuceneIndexModel
        {
            IndexName = name,
            LanguageNames = ["en"],
            ReusableContentTypeNames = ["Author", reusableType],
            Channels = [new(channel, channel) { IncludedPaths = [path] }, new("Shared", "Shared") { IncludedPaths = [path] }]
        }, [], [], LuceneVersion.LUCENE_48);
    }


    private static IndexEventWebPageItemModel Page(string channel) => new()
    {
        WebsiteChannelName = channel,
        WebPageItemTreePath = "/posts",
        ContentTypeName = "Post",
        LanguageName = "en"
    };


    private static IndexEventReusableItemModel Reusable(string contentType) => new()
    {
        ContentTypeName = contentType,
        LanguageName = "en"
    };


    private sealed class RecordingTaskLogger(IServiceProvider services, ILuceneIndexManager manager)
        : DefaultLuceneTaskLogger(
            Substitute.For<IEventLogService>(),
            services,
            manager,
            Substitute.For<IInfoProvider<ContentLanguageInfo>>(),
            Substitute.For<IInfoProvider<WebPageItemInfo>>(),
            Options.Create(new LuceneSearchOptions()))
    {
        public List<LuceneQueueItem> Tasks { get; } = [];

        public override void LogIndexTask(LuceneQueueItem task) => Tasks.Add(task);
    }
}
