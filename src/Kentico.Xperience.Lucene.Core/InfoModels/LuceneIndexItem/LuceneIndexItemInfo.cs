using CMS.DataEngine;

namespace Kentico.Xperience.Lucene.Core;

/// <summary>
/// Type information the code generator does not produce. Kept here so regenerating
/// <c>LuceneIndexItemInfo.generated.cs</c> (./scripts/Update-ObjectTypeClasses.ps1) keeps it.
/// </summary>
/// <remarks>
/// <see cref="InfoCacheAttribute"/> is declared here, not generated, because the generator can't set
/// <see cref="InfoCachePriority.NotRemovable"/>: index items are few and read on every indexing and search
/// operation, so they stay cached under memory pressure. Keep "Use hashtable" off in the class code generation
/// settings (LuceneModuleInstaller), or the generated file gets a second [InfoCache] and the build fails.
/// </remarks>
[InfoCache(InfoCacheBy.ID | InfoCacheBy.Name, Priority = InfoCachePriority.NotRemovable)]
public partial class LuceneIndexItemInfo
{
    static LuceneIndexItemInfo() =>
        // Serialize objects to the Continuous Integration repository
        TYPEINFO.ContinuousIntegrationSettings.Enabled = true;
}
