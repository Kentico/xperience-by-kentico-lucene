using CMS.Core;
using CMS.IO;
using CMS.Tests;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Scaling;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;

using AzureStorageProvider = Kentico.Xperience.AzureStorage.AzureStorageProvider;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// The decision whether index writes, resets and deletes are replayed to the other web farm servers, or a
/// search cache invalidation is broadcast instead. It follows <see cref="StorageHelper.IsSharedStorage"/>: a folder
/// on Azure Blob storage or on a file system provider registered as shared is shared, an unmapped folder is not.
/// </summary>
[TestFixture]
[NonParallelizable]
public class SharedStorageReplayTests : UnitTests
{
    private const string BlobRoot = "App_Data/SSR/Blob";
    private const string SharedRoot = "App_Data/SSR/Shared";
    private const string LocalRoot = "App_Data/SSR/Local";

    private IWebFarmService webFarmService = null!;


    protected override void RegisterTestServices()
    {
        base.RegisterTestServices();
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());

        // Resolved by the web farm task constructors.
        Service.Use<IEventLogService>(Substitute.For<IEventLogService>());
        Service.Use<ILuceneTaskProcessor>(Substitute.For<ILuceneTaskProcessor>());
        Service.Use<LuceneIndexSearcherProvider>(new LuceneIndexSearcherProvider());
    }


    [SetUp]
    public void SetUp()
    {
        // Mapping does not connect: the Azure provider creates its client on first use.
        StorageHelper.MapStoragePath($"~/{BlobRoot}", AzureStorageProvider.Create());
        StorageHelper.MapStoragePath($"~/{SharedRoot}", StorageProvider.CreateFileSystemStorageProvider(isSharedStorage: true));
        webFarmService = Substitute.For<IWebFarmService>();
    }


    [TestCase(BlobRoot, true)]
    [TestCase(SharedRoot, true)]
    [TestCase(LocalRoot, false)]
    public void IsSharedStoragePath_FollowsProvider(string root, bool expected) =>
        Assert.That(LuceneQueueWorker.IsSharedStoragePath($"{root}/Index"), Is.EqualTo(expected));


    [Test]
    public void CreateReplayTask_ReplaysOnlyIndexesOnUnsharedStorage_WithRebuildIdsAndMarkers()
    {
        var rebuildId = Guid.NewGuid();
        var roots = new Dictionary<string, string>
        {
            ["blob"] = $"{BlobRoot}/blob",
            ["shared"] = $"{SharedRoot}/shared",
            ["local"] = $"{LocalRoot}/local",
        };
        var items = roots.Keys
            .SelectMany(name => new[]
            {
                new LuceneQueueItem(Item(), LuceneTaskType.UPDATE, name),
                new LuceneQueueItem(Item(), LuceneTaskType.PUBLISH_INDEX, name) { RebuildId = rebuildId },
                new LuceneQueueItem(null!, LuceneTaskType.PUBLISH_INDEX, name) { RebuildId = rebuildId, RebuildItemCount = 1 },
            })
            .ToList();

        var task = LuceneQueueWorker.CreateReplayTask(items, name => LuceneQueueWorker.IsSharedStoragePath(roots[name]));

        Assert.That(task, Is.Not.Null);
        var replayed = task!.ToQueueItems();

        Assert.Multiple(() =>
        {
            Assert.That(replayed.Select(x => x.IndexName).Distinct(), Is.EqualTo(new[] { "local" }));
            Assert.That(replayed, Has.Count.EqualTo(3));
            Assert.That(replayed.Single(x => x.TaskType == LuceneTaskType.UPDATE).RebuildId, Is.Null);
            Assert.That(replayed.Single(x => x.IsRebuildItem).RebuildId, Is.EqualTo(rebuildId));
            Assert.That(replayed[^1].IsRebuildEnd, Is.True, "the marker comes last");
            Assert.That(replayed[^1].RebuildId, Is.EqualTo(rebuildId));
            Assert.That(replayed[^1].RebuildItemCount, Is.EqualTo(1));
        });
    }


    [Test]
    public void CreateReplayTask_AllOnSharedStorage_ReturnsNull()
    {
        var items = new List<LuceneQueueItem> { new(Item(), LuceneTaskType.UPDATE, "blob") };

        Assert.That(LuceneQueueWorker.CreateReplayTask(items, _ => true), Is.Null);
    }


    [Test]
    public void ToQueueItems_TaskFromServerWithoutRebuildIds_ProcessesAsBefore()
    {
        var task = new ProcessLuceneTasksWebFarmTask
        {
            LuceneReusableQueueItems = [new() { ItemToIndex = Item(), TaskType = LuceneTaskType.PUBLISH_INDEX, IndexName = "local" }],
            LuceneWebPageQueueItems = null,
            LuceneRebuildEndItems = null,
        };

        var item = task.ToQueueItems().Single();

        Assert.Multiple(() =>
        {
            Assert.That(item.IsRebuildItem, Is.True);
            Assert.That(item.RebuildId, Is.Null);
        });
    }


    [TestCase(BlobRoot, true)]
    [TestCase(SharedRoot, true)]
    [TestCase(LocalRoot, false)]
    public void Invalidate_BroadcastsOnlyForSharedStorage(string root, bool broadcast)
    {
        var index = CreateIndex($"{root}/Index");
        var invalidator = new LuceneSearchCacheInvalidator(new LuceneIndexSearcherProvider(), webFarmService);

        invalidator.Invalidate(index);

        webFarmService.Received(broadcast ? 1 : 0).CreateTask(Arg.Any<InvalidateSearchIndexWebFarmTask>());
    }


    private static LuceneIndex CreateIndex(string root) =>
        new(new LuceneIndexModel { IndexName = "Index", LanguageNames = ["en"], Channels = [], ReusableContentTypeNames = [] }, [], [], LuceneVersion.LUCENE_48)
        {
            StorageContext = new IndexStorageContext(Substitute.For<ILuceneIndexStorageStrategy>(), root, new IndexRetentionPolicy(0))
        };


    private static IndexEventReusableItemModel Item() => new(1, Guid.NewGuid(), "en", "Test.Item", "Item", false, 1, 1);
}
