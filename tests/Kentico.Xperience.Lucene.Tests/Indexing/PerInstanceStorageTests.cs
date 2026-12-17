using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Scaling;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;
using static Kentico.Xperience.Lucene.Tests.Indexing.LuceneTestInstance;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Two servers that each keep their own copy of the index on their own disk. Resets and index writes are replayed to
/// the other server with web farm tasks. Also covers tasks from a server that runs 16.0.1 during a rolling deploy:
/// they carry no rebuild ids.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PerInstanceStorageTests : StorageFixtureBase
{
    private string testRoot = null!;
    private LuceneTestInstance a = null!;
    private LuceneTestInstance b = null!;


    public PerInstanceStorageTests()
        : base(StorageKind.Local, "LPI")
    {
    }


    [SetUp]
    public void SetUp()
    {
        testRoot = NewTestRoot();
        a = new LuceneTestInstance("A", $"{testRoot}/A/Idx");
        b = new LuceneTestInstance("B", $"{testRoot}/B/Idx");
    }


    [TearDown]
    public void TearDown()
    {
        a.Dispose();
        b.Dispose();
        DeleteFolder(testRoot);
    }


    [Test]
    public async Task RebuildOnA_ReplayedToB_BothServeSameDocuments()
    {
        await RebuildOnAReplayedToB(Item("Old"));

        var rebuildId = a.StartRebuild(Item("X"), Item("Y"));
        a.DeliverTo(b);

        Assert.Multiple(() =>
        {
            Assert.That(LuceneRebuildIdFile.Read(b.IndexRoot), Is.EqualTo(rebuildId), "B wrote the rebuild id to its own copy");
            Assert.That(b.Titles(), Is.EqualTo(new[] { "Old" }), "B keeps serving during the rebuild");
        });

        await a.ProcessQueue(1);
        a.DeliverTo(b);
        Assert.That(b.Titles(), Is.EqualTo(new[] { "Old" }), "nothing published before the marker");

        await a.ProcessQueue();
        a.DeliverTo(b);

        Assert.Multiple(() =>
        {
            Assert.That(a.Titles(), Is.EqualTo(new[] { "X", "Y" }));
            Assert.That(b.Titles(), Is.EqualTo(new[] { "X", "Y" }));
            Assert.That(b.IndexFolders(), Has.Length.EqualTo(2));
        });
    }


    [Test]
    public async Task ContentEventsOnA_ReplayedToB()
    {
        var removed = Item("Removed");
        await RebuildOnAReplayedToB(Item("Kept"), removed);

        a.Queue.Add(Update(Item("N")));
        a.Queue.Add(Delete(removed));
        await a.ProcessQueue();
        a.DeliverTo(b);

        Assert.That(b.Titles(), Is.EqualTo(new[] { "Kept", "N" }));
    }


    [Test]
    public async Task TwoRebuildsReplayedToB_BPublishesOnlyTheNewer()
    {
        await RebuildOnAReplayedToB(Item("Old"));

        var first = a.StartRebuild(Item("First"));
        a.StartRebuild(Item("Second"));
        await a.ProcessQueue();
        a.DeliverTo(b);

        Assert.Multiple(() =>
        {
            Assert.That(a.Titles(), Is.EqualTo(new[] { "Second" }));
            Assert.That(b.Titles(), Is.EqualTo(new[] { "Second" }));
            Assert.That(b.Logged("INDEX_REBUILD_SUPERSEDED", first.ToString()), Is.True);
        });
    }


    [Test]
    public async Task RollingDeploy_TasksWithoutRebuildIds_ProcessedAsBefore()
    {
        await RebuildOnAReplayedToB(Item("Old"));

        // A server on 16.0.1 rebuilds: a reset without an id, then rebuild items without ids and no end marker. Each
        // worker run with a rebuild item publishes.
        b.Execute(new ResetIndexWebFarmTask(b.Log, b.IndexService, b.IndexManager, b.SearcherProvider)
        {
            IndexName = IndexName,
            CreatorName = "Old server",
        });
        Assert.That(b.Titles(), Is.EqualTo(new[] { "Old" }));

        b.Execute(LegacyItems(Item("L1"), Item("L2")));
        Assert.That(b.Titles(), Is.EqualTo(new[] { "L1", "L2" }));

        b.Execute(LegacyItems(Item("L3")));
        Assert.That(b.Titles(), Is.EqualTo(new[] { "L1", "L2", "L3" }));

        // Content events from the old server work as before, but the delete is now scoped to the language.
        var guid = Guid.NewGuid();
        b.Execute(LegacyItems(Item("M en", "en", guid), Item("M cs", "cs", guid)));
        b.Execute(new ProcessLuceneTasksWebFarmTask(b.Log, b.Processor, () => b.DefaultProcessor)
        {
            CreatorName = "Old server",
            LuceneReusableQueueItems = [new() { ItemToIndex = Item("M cs", "cs", guid), TaskType = LuceneTaskType.DELETE, IndexName = IndexName }],
            LuceneWebPageQueueItems = [],
        });

        Assert.That(b.Titles(), Is.EqualTo(new[] { "L1", "L2", "L3", "M en" }));
    }


    [Test]
    public async Task RebuildsStartedOnBothServers_ResetsCrossInTransit_BothKeepTheNewer()
    {
        await RebuildOnAReplayedToB(Item("Old"));

        var older = a.StartRebuild(Item("A1"));
        // Rebuild ids are ordered by their creation time, in milliseconds.
        await Task.Delay(5);
        var newer = b.StartRebuild(Item("B1"));

        // Each server receives the other's reset after starting its own rebuild.
        a.DeliverTo(b);
        b.DeliverTo(a);

        Assert.Multiple(() =>
        {
            Assert.That(LuceneRebuildIdFile.Read(a.IndexRoot), Is.EqualTo(newer));
            Assert.That(LuceneRebuildIdFile.Read(b.IndexRoot), Is.EqualTo(newer), "B ignored the older reset");
        });

        await a.ProcessQueue();
        await b.ProcessQueue();
        a.DeliverTo(b);
        b.DeliverTo(a);

        Assert.Multiple(() =>
        {
            Assert.That(a.Titles(), Is.EqualTo(new[] { "B1" }));
            Assert.That(b.Titles(), Is.EqualTo(new[] { "B1" }));
            Assert.That(a.Logged("INDEX_REBUILD_SUPERSEDED", older.ToString()), Is.True);
        });
    }


    private async Task RebuildOnAReplayedToB(params IIndexEventItemModel[] items)
    {
        await a.RebuildAndProcess(items);
        a.DeliverTo(b);
        Assert.That(b.Titles(), Is.EqualTo(a.Titles()));
    }


    /// <summary>
    /// A replay task as a 16.0.1 server sends it: rebuild items without ids, no end-marker list.
    /// </summary>
    private ProcessLuceneTasksWebFarmTask LegacyItems(params IndexEventReusableItemModel[] items) =>
        new(b.Log, b.Processor, () => b.DefaultProcessor)
        {
            CreatorName = "Old server",
            LuceneReusableQueueItems = [.. items.Select(item => new LuceneQueueItemDto<IndexEventReusableItemModel>
            {
                ItemToIndex = item,
                TaskType = LuceneTaskType.PUBLISH_INDEX,
                IndexName = IndexName,
            })],
            LuceneWebPageQueueItems = [],
        };
}
