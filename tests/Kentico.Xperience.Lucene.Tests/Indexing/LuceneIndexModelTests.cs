using CMS.Core;
using CMS.DataEngine;
using CMS.Tests;

using Kentico.Xperience.Lucene.Admin;
using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

using Lucene.Net.Util;

using Microsoft.Extensions.Hosting;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

[TestFixture]
public class LuceneIndexModelTests : UnitTests
{
    /// <summary>Stops the storage service after the Info object is captured.</summary>
    public sealed class StopException : Exception;


    protected override void RegisterTestServices()
    {
        base.RegisterTestServices();
        Service.Use<IHostEnvironment>(Substitute.For<IHostEnvironment>());
    }


    [SetUp]
    public void SetUp() => Fake<LuceneIndexItemInfo>();


    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void DisplayName_WhenBlank_IsEmpty(string? value)
    {
        var model = new LuceneIndexModel { IndexName = "Legacy", DisplayName = value! };

        Assert.That(model.DisplayName, Is.Empty);
    }


    [Test]
    public void DisplayName_WhenSet_IsTrimmedAndReturned()
    {
        var model = new LuceneIndexModel { IndexName = "Legacy", DisplayName = "  Pretty name " };

        Assert.That(model.DisplayName, Is.EqualTo("Pretty name"));
    }


    [TestCase("", "")]
    [TestCase("  ", "")]
    [TestCase("Pretty name", "Pretty name")]
    public void DisplayName_RoundTripsThroughConfigurationAndRuntimeIndex(string value, string expected)
    {
        var model = new LuceneIndexModel { IndexName = "Legacy", DisplayName = value };

        var configuration = new LuceneConfigurationModel(model);
        var mapped = configuration.ToLuceneModel();
        var index = new LuceneIndex(mapped, [], [], LuceneVersion.LUCENE_48);

        Assert.Multiple(() =>
        {
            Assert.That(configuration.DisplayName, Is.EqualTo(expected));
            Assert.That(mapped.DisplayName, Is.EqualTo(expected));
            Assert.That(index.DisplayName, Is.EqualTo(expected));
        });
    }


    [TestCase("", "")]
    [TestCase(" \t", "")]
    [TestCase("Pretty name", "Pretty name")]
    public void TryCreateIndex_StoresDisplayNameWithoutCodeNameFallback(string value, string expected)
    {
        var (service, indexProvider) = CreateService();
        LuceneIndexItemInfo? stored = null;
        indexProvider.When(p => p.Set(Arg.Any<LuceneIndexItemInfo>())).Do(c =>
        {
            stored = c.Arg<LuceneIndexItemInfo>();
            throw new StopException();
        });

        Assert.Throws<StopException>(() => service.TryCreateIndex(new LuceneIndexModel { IndexName = "Legacy", DisplayName = value }));
        Assert.That(stored?.LuceneIndexItemDisplayName, Is.EqualTo(expected));
    }


    [TestCase("", "")]
    [TestCase("  ", "")]
    [TestCase("Pretty name", "Pretty name")]
    public async Task TryEditIndexAsync_StoresDisplayNameWithoutCodeNameFallback(string value, string expected)
    {
        var (service, indexProvider) = CreateService();
        var existing = new LuceneIndexItemInfo { LuceneIndexItemId = 1, LuceneIndexItemIndexName = "Legacy", LuceneIndexItemDisplayName = "Old" };
        ((IInfoByIdProvider<LuceneIndexItemInfo>)indexProvider).GetAsync(1, Arg.Any<CancellationToken?>()).Returns(existing);
        LuceneIndexItemInfo? stored = null;
        indexProvider.SetAsync(Arg.Any<LuceneIndexItemInfo>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            stored = c.Arg<LuceneIndexItemInfo>();
            throw new StopException();
        });

        await Assert.ThrowsAsync<StopException>(() => service.TryEditIndexAsync(new LuceneIndexModel { Id = 1, IndexName = "Legacy", DisplayName = value }));
        Assert.That(stored?.LuceneIndexItemDisplayName, Is.EqualTo(expected));
    }


    [TestCase(true)]
    [TestCase(false)]
    public void TryCreateIndex_StoresLanguageFallbackSetting(bool useLanguageFallbacks)
    {
        var (service, indexProvider) = CreateService();
        LuceneIndexItemInfo? stored = null;
        indexProvider.When(p => p.Set(Arg.Any<LuceneIndexItemInfo>())).Do(c =>
        {
            stored = c.Arg<LuceneIndexItemInfo>();
            throw new StopException();
        });

        Assert.Throws<StopException>(() => service.TryCreateIndex(new LuceneIndexModel { IndexName = "Legacy", UseLanguageFallbacks = useLanguageFallbacks }));
        Assert.That(stored?.LuceneIndexItemUseLanguageFallbacks, Is.EqualTo(useLanguageFallbacks));
    }


    [TestCase(true)]
    [TestCase(false)]
    public async Task TryEditIndexAsync_StoresLanguageFallbackSetting(bool useLanguageFallbacks)
    {
        var (service, indexProvider) = CreateService();
        var existing = new LuceneIndexItemInfo { LuceneIndexItemId = 1, LuceneIndexItemIndexName = "Legacy", LuceneIndexItemUseLanguageFallbacks = !useLanguageFallbacks };
        ((IInfoByIdProvider<LuceneIndexItemInfo>)indexProvider).GetAsync(1, Arg.Any<CancellationToken?>()).Returns(existing);
        LuceneIndexItemInfo? stored = null;
        indexProvider.SetAsync(Arg.Any<LuceneIndexItemInfo>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            stored = c.Arg<LuceneIndexItemInfo>();
            throw new StopException();
        });

        await Assert.ThrowsAsync<StopException>(() => service.TryEditIndexAsync(new LuceneIndexModel { Id = 1, IndexName = "Legacy", UseLanguageFallbacks = useLanguageFallbacks }));
        Assert.That(stored?.LuceneIndexItemUseLanguageFallbacks, Is.EqualTo(useLanguageFallbacks));
    }


    [TestCase("", "Legacy (no display name)")]
    [TestCase("  ", "Legacy (no display name)")]
    [TestCase("Pretty name", "Pretty name")]
    public void ForText_ShowsCodeNameWithIndicatorWhenNotSet(string value, string expected) =>
        Assert.That(LuceneIndexDisplayName.ForText(value, "Legacy"), Is.EqualTo(expected));


    private static (DefaultLuceneConfigurationStorageService Service, IInfoProvider<LuceneIndexItemInfo> IndexProvider) CreateService()
    {
        var indexProvider = Substitute.For<IInfoProvider<LuceneIndexItemInfo>, IInfoByNameProvider<LuceneIndexItemInfo>, IInfoByIdProvider<LuceneIndexItemInfo>>();
        var service = new DefaultLuceneConfigurationStorageService(
            indexProvider,
            Substitute.For<IInfoProvider<LuceneIncludedPathItemInfo>>(),
            Substitute.For<IInfoProvider<LuceneContentTypeItemInfo>>(),
            Substitute.For<IInfoProvider<LuceneReusableContentTypeItemInfo>>(),
            Substitute.For<IInfoProvider<LuceneIndexLanguageItemInfo>>(),
            Substitute.For<IInfoProvider<CMS.ContentEngine.ChannelInfo>>());

        return (service, indexProvider);
    }
}
