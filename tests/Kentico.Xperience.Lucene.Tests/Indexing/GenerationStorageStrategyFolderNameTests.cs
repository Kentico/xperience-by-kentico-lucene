using Kentico.Xperience.Lucene.Core.Indexing;

namespace Kentico.Xperience.Lucene.Tests.Indexing;

/// <summary>
/// Tests the exact folder-name matching that replaces <c>CMS.IO.Directory.Exists</c> for generation folders.
/// </summary>
[TestFixture]
public class GenerationStorageStrategyFolderNameTests
{
    [TestCase("App_Data/LuceneSearch/Index/i-g0000001-p_True", "i-g0000001-p_True")]
    [TestCase("App_Data/LuceneSearch/Index/i-g0000001-p_True/", "i-g0000001-p_True")]
    [TestCase(@"d:\site\app_data\lucenesearch\index\i-g0000001-p_true\", "i-g0000001-p_true")]
    [TestCase(@"app_data\lucenesearch\index\i-g0000001-p_true_taxonomy", "i-g0000001-p_true_taxonomy")]
    [TestCase("i-g0000001-p_True", "i-g0000001-p_True")]
    public void GetFolderName_ReturnsLastSegment(string path, string expected) =>
        Assert.That(GenerationStorageStrategy.GetFolderName(path), Is.EqualTo(expected));


    [Test]
    public void ContainsFolder_OnlySiblingSharingPrefix_IsFalse()
    {
        // What Kentico's Azure provider reports as an existing "i-g0000001-p_True" folder.
        string[] folders = [@"d:\site\app_data\lucenesearch\index\i-g0000001-p_true_taxonomy\"];

        Assert.That(GenerationStorageStrategy.ContainsFolder(folders, "i-g0000001-p_True"), Is.False);
    }


    [Test]
    public void ContainsFolder_ExactNameInOtherCase_IsTrue()
    {
        // Azure lowercases paths; the strategy formats them with "True"/"False".
        string[] folders =
        [
            @"d:\site\app_data\lucenesearch\index\i-g0000001-p_true_taxonomy",
            @"d:\site\app_data\lucenesearch\index\i-g0000001-p_true\",
        ];

        Assert.That(GenerationStorageStrategy.ContainsFolder(folders, "i-g0000001-p_True"), Is.True);
    }


    [Test]
    public void ContainsFolder_NameIsPrefixOfQuery_IsFalse()
    {
        string[] folders = ["App_Data/LuceneSearch/Index/i-g0000001-p_True"];

        Assert.That(GenerationStorageStrategy.ContainsFolder(folders, "i-g0000001-p_True_taxonomy"), Is.False);
    }


    [Test]
    public void ContainsFolder_NoFolders_IsFalse() =>
        Assert.That(GenerationStorageStrategy.ContainsFolder([], "i-g0000001-p_True"), Is.False);
}
