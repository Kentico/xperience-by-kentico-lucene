using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

public class LuceneRebuildIdTests
{
    [Test]
    public void Abandon_UnknownId_AbandonsEveryRebuildUntilCleared()
    {
        string root = $"memory-only/{Guid.NewGuid():N}";
        var other = LuceneRebuildIdFile.NewId();

        LuceneRebuildAbandonment.Abandon(root, null);
        bool abandonedBefore = LuceneRebuildAbandonment.IsAbandoned(root, other);

        LuceneRebuildAbandonment.Clear(root);

        Assert.That(abandonedBefore, Is.True);
    }
}
