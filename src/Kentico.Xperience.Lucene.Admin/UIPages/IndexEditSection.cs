using CMS.DataEngine;
using CMS.Membership;

using Kentico.Xperience.Admin.Base;
using Kentico.Xperience.Lucene.Admin;
using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;

[assembly: UIPage(
   parentType: typeof(IndexListingPage),
   slug: PageParameterConstants.PARAMETERIZED_SLUG,
   uiPageType: typeof(IndexEditSection),
   name: "Index",
   templateName: TemplateNames.SECTION_LAYOUT,
   order: UIPageOrder.NoOrder)]

namespace Kentico.Xperience.Lucene.Admin;

/// <summary>
/// Section holding the tabs of the index inspector.
/// </summary>
[UIEvaluatePermission(SystemPermissions.VIEW)]
public class IndexEditSection : EditSectionPage<LuceneIndexItemInfo>
{
    protected override Task<string> GetObjectDisplayName(BaseInfo infoObject)
    {
        if (infoObject is LuceneIndexItemInfo index)
        {
            // Breadcrumbs and navigation show text only: an index without a display name shows its code name and an indicator.
            return Task.FromResult(LuceneIndexDisplayName.ForText(index.LuceneIndexItemDisplayName, index.LuceneIndexItemIndexName));
        }

        return base.GetObjectDisplayName(infoObject);
    }
}
