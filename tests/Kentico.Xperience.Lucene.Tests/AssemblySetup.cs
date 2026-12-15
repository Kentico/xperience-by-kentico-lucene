using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Util;

namespace Kentico.Xperience.Lucene.Tests;

/// <summary>
/// Runs once before any test under the <c>Kentico.Xperience.Lucene.Tests</c> namespace, which holds every test in this project.
/// An NUnit <see cref="SetUpFixtureAttribute"/> applies only to tests in its own namespace and the namespaces below it,
/// so keep tests that change <see cref="AnalyzerStorage"/> under this namespace.
/// </summary>
/// <remarks>
/// <see cref="AnalyzerStorage"/> keeps static mutable state, and some tests change it through
/// <see cref="AnalyzerStorage.SetAnalyzerLuceneVersion"/>. NUnit doesn't guarantee test order, so the untouched
/// default can be read reliably only here, before any test runs. The proper fix is to inject the version
/// instead of storing it statically, but that's a breaking change.
/// </remarks>
[SetUpFixture]
public class AssemblySetup
{
    /// <summary>
    /// <see cref="AnalyzerStorage.AnalyzerLuceneVersion"/> as it was before any test ran.
    /// </summary>
    public static LuceneVersion InitialAnalyzerLuceneVersion { get; private set; }


    [OneTimeSetUp]
    public void CaptureInitialState() => InitialAnalyzerLuceneVersion = AnalyzerStorage.AnalyzerLuceneVersion;
}
