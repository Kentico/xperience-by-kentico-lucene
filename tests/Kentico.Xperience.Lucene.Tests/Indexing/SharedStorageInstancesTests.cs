using Kentico.Xperience.Lucene.Core.Scaling;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;
using static Kentico.Xperience.Lucene.Tests.Indexing.LuceneTestInstance;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Two application instances (for example two app containers) that share one index folder: Azure Blob storage,
/// Amazon S3, or a local folder mapped to a file system provider registered as shared (a network share). Writes are
/// not replayed between instances; only search cache invalidations are.
/// </summary>
[TestFixture(StorageKind.Local)]
[TestFixture(StorageKind.Azure)]
[TestFixture(StorageKind.S3)]
[NonParallelizable]
public class SharedStorageInstancesTests : StorageFixtureBase
{
    private string testRoot = null!;
    private LuceneTestInstance a = null!;
    private LuceneTestInstance b = null!;


    public SharedStorageInstancesTests(StorageKind storageKind)
        : base(storageKind, "LSI")
    {
    }


    [SetUp]
    public void SetUp()
    {
        MapStorage(localAsShared: true);
        testRoot = NewTestRoot();
        string indexRoot = $"{testRoot}/Idx";
        a = new LuceneTestInstance("A", indexRoot);
        b = new LuceneTestInstance("B", indexRoot);
    }


    [TearDown]
    public void TearDown()
    {
        a.Dispose();
        b.Dispose();
        DeleteFolder(testRoot);
    }


    [Test]
    public async Task RebuildOnA_SentOnlyInvalidations_BServesNewIndexAfterInvalidation()
    {
        await a.RebuildAndProcess(Item("Old"));
        a.DeliverTo(b);
        Assert.That(b.Titles(), Is.EqualTo(new[] { "Old" }), "warms B's cached searcher");

        await a.RebuildAndProcess(Item("New"));

        Assert.Multiple(() =>
        {
            Assert.That(a.SentTasks, Is.Not.Empty.And.All.InstanceOf<InvalidateSearchIndexWebFarmTask>());
            Assert.That(b.Titles(), Is.EqualTo(new[] { "Old" }), "B keeps its cached searcher until the invalidation arrives");
        });

        a.DeliverTo(b);

        Assert.That(b.Titles(), Is.EqualTo(new[] { "New" }));
    }


    [Test]
    public async Task ContentEventOnBDuringRebuildOnA_KeptBeforeAndAfterPublish()
    {
        await a.RebuildAndProcess(Item("Old"));
        a.DeliverTo(b);

        a.StartRebuild(Item("X"));
        await a.ProcessQueue(1);

        b.Queue.Add(Update(Item("N")));
        await b.ProcessQueue();
        b.DeliverTo(a);

        Assert.That(a.Titles(), Is.EqualTo(new[] { "N", "Old" }), "published generation, before the rebuild is published");

        await a.ProcessQueue();
        a.DeliverTo(b);

        Assert.Multiple(() =>
        {
            Assert.That(a.Titles(), Is.EqualTo(new[] { "N", "X" }));
            Assert.That(b.Titles(), Is.EqualTo(new[] { "N", "X" }));
        });
    }


    [Test]
    public async Task RebuildOnBWhileRebuildOnAInProgress_AStopsAndDoesNotPublish()
    {
        await a.RebuildAndProcess(Item("Old"));

        var first = a.StartRebuild(Item("A1"), Item("A2"), Item("A3"));
        await a.ProcessQueue(1);

        // B's reset removes A's unpublished generation and records B's rebuild id in the shared folder.
        b.StartRebuild(Item("B1"));

        await a.ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(a.Logged("INDEX_REBUILD_SUPERSEDED", first.ToString()), Is.True);
            Assert.That(a.Log.Events.Count(e => e.EventCode == "INDEX_PUBLISH"), Is.EqualTo(1), "only A's first rebuild");
        });

        await b.ProcessQueue();
        b.DeliverTo(a);

        Assert.Multiple(() =>
        {
            Assert.That(a.Titles(), Is.EqualTo(new[] { "B1" }));
            Assert.That(b.Titles(), Is.EqualTo(new[] { "B1" }));
            Assert.That(b.IndexFolders(), Has.Length.EqualTo(2));
        });
    }
}
