using Lucene.Net.Util;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

[TestFixture]
public class AnalyzerStorageTests
{
    /// <remarks>
    /// Asserts the value captured by <see cref="AssemblySetup"/> rather than reading
    /// <c>AnalyzerStorage.AnalyzerLuceneVersion</c> directly: other tests change that static property,
    /// so reading it here would depend on test order.
    /// </remarks>
    [Test]
    public void AnalyzerLuceneVersion_DefaultsToLucene48()
        => Assert.That(AssemblySetup.InitialAnalyzerLuceneVersion, Is.EqualTo(LuceneVersion.LUCENE_48));
}
