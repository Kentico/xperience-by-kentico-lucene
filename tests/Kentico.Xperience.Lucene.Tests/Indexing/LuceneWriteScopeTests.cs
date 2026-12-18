using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

public class LuceneWriteScopeTests
{
    [Test]
    public void For_OtherIndex_ReturnsNoScope()
    {
        var rebuildId = Guid.CreateVersion7();

        using var scope = LuceneWriteScope.Begin("IndexA", LuceneWriteTarget.Rebuild, rebuildId);

        Assert.Multiple(() =>
        {
            Assert.That(LuceneWriteScope.For("IndexA")?.RebuildId, Is.EqualTo(rebuildId));
            Assert.That(LuceneWriteScope.For("IndexB"), Is.Null, "a write to another index is a live write");
        });
    }


    [Test]
    public void Dispose_RestoresOuterScope()
    {
        using (LuceneWriteScope.Begin("IndexA", LuceneWriteTarget.Rebuild, null))
        {
            using (LuceneWriteScope.Begin("IndexB", LuceneWriteTarget.Live, null))
            {
                Assert.That(LuceneWriteScope.For("IndexA"), Is.Null);
            }

            Assert.That(LuceneWriteScope.For("IndexA"), Is.Not.Null);
        }

        Assert.That(LuceneWriteScope.For("IndexA"), Is.Null);
    }
}
