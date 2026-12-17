using Kentico.Xperience.Lucene.Core.Indexing;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;
using static Kentico.Xperience.Lucene.Tests.Indexing.LuceneTestInstance;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Index writes that fail part way through a batch, on local storage (the failures are injected through folder
/// paths that can't be created).
/// </summary>
[TestFixture]
[NonParallelizable]
public class WriteFailureTests : StorageFixtureBase
{
    private string testRoot = null!;
    private LuceneTestInstance instance = null!;


    public WriteFailureTests()
        : base(StorageKind.Local, "LWF")
    {
    }


    [SetUp]
    public void SetUp()
    {
        testRoot = NewTestRoot();
        instance = new LuceneTestInstance("A", $"{testRoot}/Idx");
    }


    [TearDown]
    public void TearDown()
    {
        instance.Dispose();
        DeleteFolder(testRoot);
    }


    [Test]
    public async Task ContentEvent_UnpublishedWriteFails_RebuildIsNotPublished_PublishedKeepsChange()
    {
        await instance.RebuildAndProcess(Item("Old"));

        var rebuildId = instance.StartRebuild(Item("X"));
        instance.Queue.Insert(0, Update(Item("N")));

        instance.Storage.BreakWrites = model => !model.IsPublished;
        await instance.ProcessQueue(1);
        instance.Storage.BreakWrites = null;

        await instance.ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(instance.Titles(), Is.EqualTo(new[] { "N", "Old" }), "the rebuild without N was not published");
            Assert.That(instance.Logged("INDEX_WRITE_UNPUBLISHED"), Is.True);
            Assert.That(instance.Logged("INDEX_REBUILD_ABANDONED", rebuildId.ToString()), Is.True);
            Assert.That(LuceneRebuildIdFile.Read(instance.IndexRoot), Is.EqualTo(rebuildId), "abandoning does not change the rebuild order");
        });
    }


    [Test]
    public async Task ContentEvent_FirstRebuildWriteFails_RebuildIsNotPublished()
    {
        var rebuildId = instance.StartRebuild(Item("X"));
        instance.Queue.Insert(0, Update(Item("N")));

        instance.Storage.BreakWrites = model => !model.IsPublished;
        await instance.ProcessQueue(1);
        instance.Storage.BreakWrites = null;

        await instance.ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(instance.PublishedGeneration, Is.Null, "the rebuild without N was not published");
            Assert.That(instance.Logged("INDEX_WRITE_FAILED"), Is.True);
            Assert.That(instance.Logged("INDEX_REBUILD_ABANDONED", rebuildId.ToString()), Is.True);
        });
    }


    [Test]
    public async Task ContentEvent_UnpublishedWriteFails_NextRebuildIsPublished()
    {
        await instance.RebuildAndProcess(Item("Old"));

        instance.StartRebuild(Item("X"));
        instance.Queue.Insert(0, Update(Item("N")));

        instance.Storage.BreakWrites = model => !model.IsPublished;
        await instance.ProcessQueue(1);
        instance.Storage.BreakWrites = null;
        await instance.ProcessQueue();

        await instance.RebuildAndProcess(Item("Y"));

        Assert.That(instance.Titles(), Is.EqualTo(new[] { "Y" }));
    }


    [Test]
    public async Task ProcessorDecorator_RebuildWriteFails_RebuildIsNotPublishedLater()
    {
        await instance.RebuildAndProcess(Item("Old"));
        var decorator = new RecordingProcessor(instance.Processor);

        instance.StartRebuild(Item("X1"), Item("X2"));

        instance.Storage.BreakWrites = model => !model.IsPublished;
        await instance.ProcessQueueWith(decorator, 1);
        instance.Storage.BreakWrites = null;

        await instance.ProcessQueueWith(decorator);

        Assert.Multiple(() =>
        {
            Assert.That(instance.Titles(), Is.EqualTo(new[] { "Old" }), "the rebuild without X1 was not published");
            Assert.That(instance.Logged("INDEX_REBUILD_ABANDONED"), Is.True);
        });

        await instance.RebuildAndProcess(Item("Y"));
        Assert.That(instance.Titles(), Is.EqualTo(new[] { "Y" }), "a new rebuild is published");
    }


    [Test]
    public async Task ProcessorDecorator_ContentEventUnpublishedWriteFails_RebuildIsNotPublished()
    {
        await instance.RebuildAndProcess(Item("Old"));
        var decorator = new RecordingProcessor(instance.Processor);

        instance.StartRebuild(Item("X"));
        instance.Queue.Insert(0, Update(Item("N")));

        instance.Storage.BreakWrites = model => !model.IsPublished;
        await instance.ProcessQueueWith(decorator, 1);
        instance.Storage.BreakWrites = null;

        await instance.ProcessQueueWith(decorator);

        Assert.That(instance.Titles(), Is.EqualTo(new[] { "N", "Old" }), "the rebuild without N was not published");
    }


    [Test]
    public async Task ContentEvent_PublishedWriteFails_RebuildGetsChangeAndIsPublished()
    {
        await instance.RebuildAndProcess(Item("Old"));

        instance.StartRebuild(Item("X"));
        instance.Queue.Add(Update(Item("N")));

        instance.Storage.BreakWrites = model => model.IsPublished;
        await instance.ProcessQueue();
        instance.Storage.BreakWrites = null;

        Assert.Multiple(() =>
        {
            Assert.That(instance.Titles(), Is.EqualTo(new[] { "N", "X" }), "the change reached the rebuild");
            Assert.That(instance.Logged("INDEX_WRITE_FAILED"), Is.True);
        });
    }
}
