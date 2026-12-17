using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

public class LuceneRebuildIdTests
{
    [Test]
    public void NewIdAfter_RecordedIdFromServerWithClockAhead_IsNewer()
    {
        var ahead = Guid.CreateVersion7(DateTimeOffset.UtcNow.AddMinutes(5));

        var id = LuceneRebuildIdFile.NewIdAfter(ahead);

        Assert.That(LuceneRebuildIdFile.IsNewer(id, ahead), Is.True);
    }


    [Test]
    public void NewIdAfter_OlderRecordedId_IsNewer()
    {
        var older = LuceneRebuildIdFile.NewId();

        Assert.That(LuceneRebuildIdFile.IsNewer(LuceneRebuildIdFile.NewIdAfter(older), older), Is.True);
    }


    [Test]
    public void Abandon_UnknownId_AbandonsEveryRebuildUntilCleared()
    {
        string root = $"memory-only/{Guid.NewGuid():N}";
        var ahead = Guid.CreateVersion7(DateTimeOffset.UtcNow.AddMinutes(5));

        LuceneRebuildAbandonment.Abandon(root, null);
        bool abandonedBefore = LuceneRebuildAbandonment.IsCurrentAbandoned(root, ahead);

        LuceneRebuildAbandonment.Clear(root);

        Assert.That(abandonedBefore, Is.True, "a rebuild from a server whose clock is ahead is abandoned too");
    }
}
