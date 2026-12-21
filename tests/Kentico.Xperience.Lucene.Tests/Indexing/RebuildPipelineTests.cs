using CMS.Core;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Documents;

using static Kentico.Xperience.Lucene.Tests.Indexing.GenerationStorageStrategyStorageTests;

using CmsDirectory = CMS.IO.Directory;
using CmsFile = CMS.IO.File;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Runs rebuilds, content events and direct writes through <see cref="DefaultLuceneClient"/> and
/// <see cref="DefaultLuceneTaskProcessor"/> against real index folders: local storage, Kentico's Azure Blob provider
/// backed by Azurite and Kentico's Amazon S3 provider backed by S3Mock (emulators started with Testcontainers; needs
/// Docker). Searches go through <see cref="LuceneIndexSearcherProvider"/>, so they also check that the cached searcher
/// is invalidated.
/// </summary>
[TestFixture(StorageKind.Local)]
[TestFixture(StorageKind.Azure)]
[TestFixture(StorageKind.S3)]
[NonParallelizable]
public class RebuildPipelineTests : StorageFixtureBase
{
    private const string IndexName = LuceneTestInstance.IndexName;

    private string testRoot = null!;
    private string indexRoot = null!;
    private LuceneTestInstance instance = null!;


    public RebuildPipelineTests(StorageKind storageKind)
        : base(storageKind, "LRP")
    {
    }


    private RecordingEventLog log = null!;
    private TestStrategy strategy = null!;
    private LuceneIndex index = null!;
    private LuceneIndexSearcherProvider searcherProvider = null!;
    private DefaultLuceneClient client = null!;
    private DefaultLuceneTaskProcessor processor = null!;
    private DefaultLuceneIndexService indexService = null!;
    private List<LuceneQueueItem> queue = null!;


    [SetUp]
    public void SetUp()
    {
        MapStorage();
        testRoot = NewTestRoot();
        indexRoot = $"{testRoot}/Idx";
        instance = new LuceneTestInstance("A", indexRoot);
        log = instance.Log;
        strategy = instance.Strategy;
        index = instance.Index;
        searcherProvider = instance.SearcherProvider;
        client = instance.Client;
        processor = instance.Processor;
        indexService = instance.IndexService;
        queue = instance.Queue;
    }


    [TearDown]
    public void TearDown()
    {
        instance.Dispose();
        DeleteFolder(testRoot);
    }


    [Test]
    public async Task RebuildTwice_SearchDuringSecondRebuild_ServesFirstRebuildThenSecond()
    {
        await RebuildAndProcess(Item("A"), Item("B"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));

        StartRebuild(Item("C"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }), "search during the rebuild");

        await ProcessQueue();
        Assert.That(Titles(), Is.EqualTo(new[] { "C" }));
    }


    [Test]
    public async Task InterruptedRebuild_ThenItemDeleted_NextRebuildDoesNotKeepIt()
    {
        await RebuildAndProcess(Item("A"), Item("B"));

        // The second rebuild indexes both items, then the application stops before its marker.
        StartRebuild(Item("A"), Item("B"));
        await ProcessQueue(2);
        queue.Clear();

        // B is deleted, and the next rebuild no longer finds it.
        await RebuildAndProcess(Item("A"));

        Assert.That(Titles(), Is.EqualTo(new[] { "A" }));
    }


    [Test]
    public async Task RebuildItemsSplitOverTwoRuns_NothingPublishedBeforeMarker()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        StartRebuild(Item("A"), Item("B"), Item("C"));
        await ProcessQueue(2);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
        });

        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B", "C" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration + 1));
        });
    }


    [Test]
    public async Task ZeroItemRebuild_PublishesEmptyGeneration()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        await RebuildAndProcess();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.Empty);
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration + 1));
        });
    }


    [Test]
    public async Task EveryRebuildItemFails_NothingPublished_OldGenerationServes_ErrorLogged()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        await RebuildAndProcess(Item("fail 1"), Item("fail 2"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
            Assert.That(log.Events.Any(e => e.EventType == EventTypeEnum.Error && e.EventCode == "INDEX_REBUILD_FAILED"), Is.True);
            Assert.That(LuceneRebuildIdFile.IsRebuildInterrupted(index.StorageContext), Is.True, "the unpublished generation is left for the startup warning");
        });
    }


    [Test]
    public async Task SomeRebuildItemsFail_PublishedWithoutThem_CountLogged()
    {
        await RebuildAndProcess(Item("Old"));

        await RebuildAndProcess(Item("A"), Item("fail 1"), Item("B"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));
            Assert.That(log.Events.Any(e => e.EventType == EventTypeEnum.Warning
                && e.EventCode == "INDEX_REBUILD_ITEMS_FAILED"
                && e.EventDescription.Contains("1 of 3")), Is.True);
        });
    }


    [Test]
    public async Task SecondRebuildWhileFirstStillQueued_FirstStopsAndDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));

        var first = StartRebuild(Item("A"), Item("B"));
        StartRebuild(Item("C"));
        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "C" }));
            Assert.That(SupersededLogged(first), Is.True);
        });
    }


    [Test]
    public async Task RebuildIdFileChangedByAnotherInstance_RebuildStopsAndDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        var rebuildId = StartRebuild(Item("A"), Item("B"));
        LuceneRebuildIdFile.Write(indexRoot, Guid.NewGuid());
        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
            Assert.That(SupersededLogged(rebuildId), Is.True);
        });
    }


    [Test]
    public async Task RebuildIdFileChangedBeforePublish_RebuildDoesNotPublish()
    {
        await RebuildAndProcess(Item("Old"));

        StartRebuild(Item("A"));
        await ProcessQueue(1);
        LuceneRebuildIdFile.Write(indexRoot, Guid.NewGuid());
        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
    }


    [TestCase(false)]
    [TestCase(true)]
    public async Task UnpublishedGenerationPresent_DirectUpsertAndDelete_VisibleAtOnceAndAfterPublish(bool withFacets)
    {
        strategy.UseFacets = withFacets;
        var a = Item("A");
        var b = Item("B");
        await RebuildAndProcess(a, b);
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }), "warms the cached searcher");

        StartRebuild(a, b);
        await ProcessQueue(2);

        await client.UpsertRecords([Document(Item("N"))], IndexName, CancellationToken.None);
        await client.DeleteRecords([b.ItemGuid.ToString()], IndexName);

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "before the rebuild is published");

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "after the rebuild is published");
    }


    [Test]
    public async Task UnpublishedGenerationPresent_ContentEvents_VisibleAtOnceAndAfterPublish()
    {
        var a = Item("A");
        var b = Item("B");
        await RebuildAndProcess(a, b);
        Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));

        StartRebuild(a, b);
        await ProcessQueue(2);

        await processor.ProcessLuceneTasks(
        [
            new LuceneQueueItem(Item("N"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(b, LuceneTaskType.DELETE, IndexName),
        ], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "before the rebuild is published");

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }), "after the rebuild is published");
    }


    [Test]
    public async Task UnpublishedGenerationUnreadable_PublishedWriteStillSucceeds()
    {
        await RebuildAndProcess(Item("A"));
        Assert.That(Titles(), Is.EqualTo(new[] { "A" }));

        // A broken unpublished generation, as left by a crash: its commit point is garbage.
        var published = index.StorageContext.TryGetPublishedIndex()!;
        string unpublishedPath = $"{indexRoot}/i-g{published.Generation + 1:0000000}-p_False";
        CmsDirectory.CreateDirectory(unpublishedPath);
        CmsFile.WriteAllText($"{unpublishedPath}/segments_1", "not a Lucene commit");
        CmsFile.WriteAllText($"{unpublishedPath}/segments.gen", "not a Lucene commit");

        await client.UpsertRecords([Document(Item("N"))], IndexName, CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "N" }));
            Assert.That(log.Events.Any(e => e.EventCode == "INDEX_WRITE_UNPUBLISHED"), Is.True);
        });
    }


    [Test]
    public async Task StrategyReturnsNullForOneLanguage_OtherLanguagesStay()
    {
        var guid = Guid.NewGuid();
        await RebuildAndProcess(Item("A en", "en", guid), Item("A cs", "cs", guid));

        strategy.NullNames.Add("A en");
        await processor.ProcessLuceneTasks([new LuceneQueueItem(Item("A en", "en", guid), LuceneTaskType.UPDATE, IndexName)], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A cs" }));
    }


    [Test]
    public async Task DeleteEventForOneLanguage_OtherLanguagesStay()
    {
        var guid = Guid.NewGuid();
        await RebuildAndProcess(Item("A en", "en", guid), Item("A cs", "cs", guid));

        await processor.ProcessLuceneTasks([new LuceneQueueItem(Item("A cs", "cs", guid), LuceneTaskType.DELETE, IndexName)], CancellationToken.None);

        Assert.That(Titles(), Is.EqualTo(new[] { "A en" }));
    }


    [Test]
    public async Task OneItemThrows_RestOfItsBatchIsIndexed()
    {
        await RebuildAndProcess();

        await processor.ProcessLuceneTasks(
        [
            new LuceneQueueItem(Item("A"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(Item("fail 1"), LuceneTaskType.UPDATE, IndexName),
            new LuceneQueueItem(Item("B"), LuceneTaskType.UPDATE, IndexName),
        ], CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "A", "B" }));
            Assert.That(log.Events.Count(e => e.EventCode == "INDEX_ITEM_FAILED"), Is.EqualTo(1));
        });
    }


    [Test]
    public async Task ResetWithReaderOpenOnPublishedGeneration_DoesNotFail()
    {
        await RebuildAndProcess(Item("A"));

        using (var lease = searcherProvider.Acquire(index))
        {
            Assert.DoesNotThrow(() => indexService.ResetIndex(index));
            Assert.That(lease.Searcher.IndexReader.NumDocs, Is.EqualTo(1));
        }

        Assert.That(index.StorageContext.TryGetPublishedIndex(), Is.Not.Null);
    }


    [Test]
    public async Task SeveralRebuilds_KeepTwoGenerations()
    {
        for (int i = 0; i < 4; i++)
        {
            StartRebuild(Item($"R{i}"));
            Assert.That(IndexFolders(), Has.Length.LessThanOrEqualTo(2), $"during rebuild {i}");

            await ProcessQueue();
            Assert.That(IndexFolders(), Has.Length.LessThanOrEqualTo(2), $"after rebuild {i}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(IndexFolders(), Has.Length.EqualTo(2));
            Assert.That(Titles(), Is.EqualTo(new[] { "R3" }));
        });
    }


    [Test]
    public async Task RebuildIdFile_IsNotAGenerationAndSurvivesCleanup()
    {
        var rebuildId = StartRebuild(Item("A"));
        await ProcessQueue();
        await RebuildAndProcess(Item("B"));

        Assert.Multiple(() =>
        {
            Assert.That(LuceneRebuildIdFile.Read(indexRoot), Is.Not.Null.And.Not.EqualTo(rebuildId));
            Assert.That(IndexFolders(), Has.Length.EqualTo(2));
            Assert.That(LuceneRebuildIdFile.IsRebuildInterrupted(index.StorageContext), Is.False);
        });
    }


    [Test]
    public async Task PublishFails_OldGenerationServes_StartupWarns_NextRebuildPublishes()
    {
        await RebuildAndProcess(Item("Old"));
        int publishedGeneration = index.StorageContext.TryGetPublishedIndex()!.Generation;

        instance.Storage.FailPublish = true;
        await RebuildAndProcess(Item("A"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(index.StorageContext.TryGetPublishedIndex()!.Generation, Is.EqualTo(publishedGeneration));
            Assert.That(instance.Logged(nameof(DefaultLuceneTaskProcessor.ProcessLuceneTasks), "Could not publish"), Is.True);
            Assert.That(instance.Logged("INDEX_PUBLISH"), Is.True, "the first rebuild was published");
        });

        // A content event still reaches the published generation and the unpublished one left behind.
        await processor.ProcessLuceneTasks([LuceneTestInstance.Update(Item("N"))], CancellationToken.None);
        Assert.That(Titles(), Is.EqualTo(new[] { "N", "Old" }));

        var startupLog = new RecordingEventLog();
        LuceneRebuildIdFile.WarnAboutInterruptedRebuilds([index], startupLog);
        Assert.That(startupLog.Events.Any(e => e.EventCode == "INDEX_REBUILD_INTERRUPTED"), Is.True);

        instance.Storage.FailPublish = false;
        await RebuildAndProcess(Item("B"));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "B" }));
            Assert.That(IndexFolders(), Has.Length.EqualTo(2));
        });
    }


    [Test]
    public async Task StartupCheck_AfterPublishedRebuild_DoesNotWarn()
    {
        await RebuildAndProcess(Item("A"));

        var startupLog = new RecordingEventLog();
        LuceneRebuildIdFile.WarnAboutInterruptedRebuilds([index], startupLog);

        Assert.That(startupLog.Events, Is.Empty);
    }


    [Test]
    public async Task StartupCheck_RestartDuringRebuild_Warns()
    {
        await RebuildAndProcess(Item("A"));
        StartRebuild(Item("B"), Item("C"));
        await ProcessQueue(1);

        // The application stops: the in-memory queue is lost.
        queue.Clear();

        var startupLog = new RecordingEventLog();
        LuceneRebuildIdFile.WarnAboutInterruptedRebuilds([index], startupLog);

        Assert.Multiple(() =>
        {
            Assert.That(startupLog.Events.Single().EventCode, Is.EqualTo("INDEX_REBUILD_INTERRUPTED"));
            Assert.That(Titles(), Is.EqualTo(new[] { "A" }));
        });
    }


    [Test]
    public void RebuildIdFile_ReadOnLongLivedThread_SeesEveryNewId()
    {
        // The queue worker reads the id file on one long-lived thread, while rebuilds write it on request threads.
        // The Azure and S3 providers cache file metadata per request, and a worker thread never ends its request.
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Guid? readFirst = null;
        Guid? readSecond = null;
        using var written = new ManualResetEventSlim();
        using var read = new ManualResetEventSlim();
        Exception? workerError = null;

        var worker = new Thread(() =>
        {
            try
            {
                readFirst = LuceneRebuildIdFile.Read(indexRoot);
                read.Set();
                written.Wait();
                readSecond = LuceneRebuildIdFile.Read(indexRoot);
            }
            catch (Exception ex)
            {
                workerError = ex;
                read.Set();
            }
        });

        LuceneRebuildIdFile.Write(indexRoot, first);
        // Without flow the worker gets its own thread context, as the queue worker has.
        using (ExecutionContext.SuppressFlow())
        {
            worker.Start();
        }

        read.Wait();
        LuceneRebuildIdFile.Write(indexRoot, second);
        written.Set();
        worker.Join();

        Assert.Multiple(() =>
        {
            Assert.That(workerError, Is.Null);
            Assert.That(readFirst, Is.EqualTo(first));
            Assert.That(readSecond, Is.EqualTo(second));
        });
    }

    [Test]
    public async Task ContentEventQueuedAfterRebuildItem_InSameBatch_IsKeptAfterPublish()
    {
        await RebuildAndProcess(Item("Old"));

        var guid = Guid.NewGuid();
        StartRebuild(Item("Snapshot", "en", guid));
        queue.Add(LuceneTestInstance.Update(Item("Edited", "en", guid)));

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Edited" }));
    }


    [Test]
    public async Task DeleteQueuedAfterRebuildItem_InSameBatch_IsKeptAfterPublish()
    {
        await RebuildAndProcess(Item("Old"));

        var removed = Item("Removed");
        StartRebuild(Item("Kept"), removed);
        queue.Add(LuceneTestInstance.Delete(removed));

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Kept" }));
    }


    [Test]
    public async Task UpdateThenDeleteOfAllLanguages_InSameBatch_ItemIsRemoved()
    {
        await RebuildAndProcess(Item("Old"));

        var item = Item("N");
        queue.Add(LuceneTestInstance.Update(item));
        queue.Add(LuceneTestInstance.Delete(Item("N", string.Empty, item.ItemGuid)));
        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
    }

    [Test]
    public async Task DeleteThenFailingUpdateOfSameItem_InSameBatch_ItemIsRemoved()
    {
        var item = Item("N");
        await RebuildAndProcess(Item("Old"), item);

        strategy.OnMap = mapped =>
        {
            if (mapped.Name == "N")
            {
                throw new InvalidOperationException("Mapping fails.");
            }
        };
        queue.Add(LuceneTestInstance.Delete(item));
        queue.Add(LuceneTestInstance.Update(item));
        await ProcessQueue();
        strategy.OnMap = null;

        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
    }


    [Test]
    public async Task ProcessorPassesOnSomeRebuildItems_PartialRebuildIsNotPublished()
    {
        await RebuildAndProcess(Item("Old"));

        var rebuildId = StartRebuild(Item("A"), Item("B"));
        await instance.ProcessQueueWith(new FirstItemProcessor(instance.DefaultProcessor));

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }), "the partial generation was not published");
            Assert.That(instance.Logged("INDEX_REBUILD_FAILED", rebuildId.ToString()), Is.True);
        });
    }

    [Test]
    public async Task StandaloneProcessor_RebuildIsNotPublishedByDefaultProcessor()
    {
        await RebuildAndProcess(Item("Old"));

        var rebuildId = StartRebuild(Item("New"));
        await instance.ProcessQueueWith(new StandaloneProcessor());

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }), "the empty rebuilt generation was not published");
            Assert.That(instance.Logged("INDEX_REBUILD_FAILED", rebuildId.ToString()), Is.True);
        });
    }

    [Test]
    public async Task UpdateThenDeleteOfSameItem_InSameBatch_ItemIsRemoved()
    {
        await RebuildAndProcess(Item("Old"));

        var item = Item("N");
        queue.Add(LuceneTestInstance.Update(item));
        queue.Add(LuceneTestInstance.Delete(item));
        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
    }

    [Test]
    public async Task NewerRebuildStartsWhileBatchIsMapped_OlderItemsAreNotWrittenToIt()
    {
        await RebuildAndProcess(Item("Old"));

        var first = StartRebuild(Item("A1"), Item("A2"), Item("A3"));
        strategy.OnMap = item =>
        {
            if (item.Name == "A2")
            {
                strategy.OnMap = null;
                StartRebuild(Item("B1"));
            }
        };

        await ProcessQueue(4);

        Assert.Multiple(() =>
        {
            Assert.That(SupersededLogged(first), Is.True);
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
        });

        await ProcessQueue();

        Assert.That(Titles(), Is.EqualTo(new[] { "B1" }));
    }


    [Test]
    public async Task SupersededRebuildCanceled_NewerAbandonedRebuildStaysAbandoned()
    {
        await RebuildAndProcess(Item("Old"));

        StartRebuild(Item("A1"), Item("A2"));
        var olderItems = queue.Take(2).ToList();
        queue.Clear();

        var newer = StartRebuild(Item("B1"));
        LuceneRebuildAbandonment.Abandon(indexRoot, newer);

        // Its items are left unprocessed: the older rebuild is stopped.
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThatAsync(() => processor.ProcessLuceneTasks(olderItems, cancellation.Token), Throws.InstanceOf<OperationCanceledException>());

        Assert.That(LuceneRebuildAbandonment.IsAbandoned(indexRoot, newer), Is.True);
    }

    [Test]
    public async Task ProcessingCanceledDuringRebuild_Throws_AndRebuildIsNotPublished()
    {
        await RebuildAndProcess(Item("Old"));

        var rebuildId = StartRebuild(Item("A1"), Item("Cancel"), Item("A3"));
        var items = queue.Take(3).ToList();
        var marker = queue[3];
        queue.Clear();

        using var cancellation = new CancellationTokenSource();
        strategy.OnMap = item =>
        {
            if (item.Name == "Cancel")
            {
                cancellation.Cancel();
            }
        };

        await Assert.ThatAsync(() => processor.ProcessLuceneTasks(items, cancellation.Token), Throws.InstanceOf<OperationCanceledException>());

        // The marker arrives in a later run.
        strategy.OnMap = null;
        await processor.ProcessLuceneTasks([marker], CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(instance.Logged("INDEX_REBUILD_FAILED", rebuildId.ToString()), Is.True);
        });
    }


    [Test]
    public async Task ClientDecorator_RebuildItemsDoNotChangePublishedIndexBeforeMarker()
    {
        await RebuildAndProcess(Item("Old"));

        instance.Processor = instance.CreateProcessor(new ForwardingClient(client));
        StartRebuild(Item("New"));

        await ProcessQueue(1);
        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }), "the rebuild item went to the unpublished generation only");

        await ProcessQueue();
        Assert.That(Titles(), Is.EqualTo(new[] { "New" }));
    }


    [Test]
    public async Task DirectWriteOnLongLivedThread_AfterRebuildStartsElsewhere_ReachesRebuild()
    {
        await RebuildAndProcess(Item("Old"));

        // A background thread that writes directly, as custom code may, keeps its own storage metadata cache.
        using var warmed = new ManualResetEventSlim();
        using var rebuildStarted = new ManualResetEventSlim();
        Exception? workerError = null;

        var worker = new Thread(() =>
        {
            try
            {
                client.UpsertRecords([Document(Item("W1"))], LuceneTestInstance.IndexName, CancellationToken.None).GetAwaiter().GetResult();
                warmed.Set();
                rebuildStarted.Wait();
                client.UpsertRecords([Document(Item("W2"))], LuceneTestInstance.IndexName, CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                workerError = ex;
                warmed.Set();
            }
        });

        using (ExecutionContext.SuppressFlow())
        {
            worker.Start();
        }

        warmed.Wait();
        StartRebuild(Item("X"));
        rebuildStarted.Set();
        worker.Join();

        await ProcessQueue();

        Assert.Multiple(() =>
        {
            Assert.That(workerError, Is.Null);
            Assert.That(Titles(), Is.EqualTo(new[] { "W2", "X" }), "W1 was written before the rebuild and is not in it");
        });
    }


    [Test]
    public async Task ProcessingCanceledBeforeRebuildItemsOfLaterBatch_RebuildIsNotPublished()
    {
        await RebuildAndProcess(Item("Old"));

        var rebuildId = StartRebuild(Item("A1"));
        var rebuildItem = queue[0];
        var marker = queue[1];
        queue.Clear();

        using var cancellation = new CancellationTokenSource();
        strategy.OnMap = item =>
        {
            if (item.Name == "Cancel")
            {
                cancellation.Cancel();
            }
        };

        // The rebuild item is in the second batch, which is never processed.
        await Assert.ThatAsync(
            () => processor.ProcessLuceneTasks([LuceneTestInstance.Update(Item("Cancel")), rebuildItem], cancellation.Token, maximumBatchSize: 1),
            Throws.InstanceOf<OperationCanceledException>());

        strategy.OnMap = null;
        await processor.ProcessLuceneTasks([marker], CancellationToken.None);

        Assert.Multiple(() =>
        {
            Assert.That(Titles(), Is.EqualTo(new[] { "Old" }));
            Assert.That(instance.Logged("INDEX_REBUILD_FAILED", rebuildId.ToString()), Is.True);
        });
    }


    [Test]
    public async Task ProcessingCanceledAfterContentEventInSameBatch_ChangeIsSearchable()
    {
        await RebuildAndProcess(Item("Old"));
        Assert.That(Titles(), Is.EqualTo(new[] { "Old" }), "the searcher is cached before the change");

        StartRebuild(Item("Cancel"));
        var rebuildItem = queue[0];
        queue.Clear();

        using var cancellation = new CancellationTokenSource();
        strategy.OnMap = item =>
        {
            if (item.Name == "Cancel")
            {
                cancellation.Cancel();
            }
        };

        await Assert.ThatAsync(
            () => processor.ProcessLuceneTasks([LuceneTestInstance.Update(Item("N")), rebuildItem], cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());

        Assert.That(Titles(), Is.EqualTo(new[] { "N", "Old" }));
    }


    [Test]
    public async Task ProcessorDecorator_EmptyRebuild_IsPublished()
    {
        await RebuildAndProcess(Item("Old"));

        StartRebuild();
        var decorator = new RecordingProcessor(processor);
        await instance.ProcessQueueWith(decorator);

        Assert.Multiple(() =>
        {
            Assert.That(decorator.Received, Is.Empty, "the custom processor gets no end markers");
            Assert.That(Titles(), Is.Empty);
        });
    }


    [Test]
    public async Task ProcessorDecorator_ReceivesNoEndMarkers_AndRebuildIsPublished()
    {
        await RebuildAndProcess(Item("Old"));

        StartRebuild(Item("New"));
        var items = queue.ToList();
        queue.Clear();

        var decorator = new RecordingProcessor(processor);
        await LuceneQueueWorker.ReplayAndProcess(items, decorator, instance.WebFarmService, _ => false, () => instance.DefaultProcessor);

        Assert.Multiple(() =>
        {
            Assert.That(decorator.Received, Has.Count.EqualTo(1));
            Assert.That(decorator.Received.All(x => x.ItemToIndex is not null), Is.True, "no end-of-rebuild markers");
            Assert.That(Titles(), Is.EqualTo(new[] { "New" }), "published as in 16.0.1, by any run with a rebuild item");
        });
    }


    private Guid StartRebuild(params IIndexEventItemModel[] items) => instance.StartRebuild(items);


    private Task RebuildAndProcess(params IIndexEventItemModel[] items) => instance.RebuildAndProcess(items);


    private Task ProcessQueue(int? count = null) => instance.ProcessQueue(count);


    private string[] Titles() => instance.Titles();


    private bool SupersededLogged(Guid rebuildId) => instance.Logged("INDEX_REBUILD_SUPERSEDED", rebuildId.ToString());


    private string[] IndexFolders() => instance.IndexFolders();


    private static IndexEventReusableItemModel Item(string name, string language = "en", Guid? guid = null) =>
        LuceneTestInstance.Item(name, language, guid);


    private Document Document(IIndexEventItemModel item) => instance.Document(item);
}
