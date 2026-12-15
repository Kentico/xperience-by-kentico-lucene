#nullable enable

using System.Collections.Generic;
using System.Linq;

using Kentico.PageBuilder.Web.Mvc.PageTemplates;
using Kentico.Xperience.Admin.Base.FormAnnotations;
using Kentico.Xperience.Lucene.Core;

namespace DancingGoat.Search;

/// <summary>
/// Search page template properties. Each search page can search a different Lucene index.
/// </summary>
public sealed class DancingGoatSearchPageTemplateProperties : IPageTemplateProperties
{
    /// <summary>
    /// Code name of the searched Lucene index. When empty, <see cref="DancingGoatSearchIndexingStrategy.INDEX_NAME"/> is searched.
    /// </summary>
    [ObjectCodeNameSelectorComponent(LuceneIndexItemInfo.OBJECT_TYPE, Label = "Search index", ExplanationText = "The Lucene index this page searches.", MaximumItems = 1, Order = 1)]
    public IEnumerable<string> IndexNames { get; set; } = [];

    /// <summary>
    /// When enabled, results are not limited to the page's language, so the page also lists documents
    /// indexed in other languages (for example language fallbacks).
    /// </summary>
    [CheckBoxComponent(Label = "Include all languages", ExplanationText = "Show indexed documents in every language, not only the page's language.", Order = 2)]
    public bool IncludeAllLanguages { get; set; }

    public string GetIndexName()
    {
        var indexName = IndexNames?.FirstOrDefault();

        return string.IsNullOrWhiteSpace(indexName) ? DancingGoatSearchIndexingStrategy.INDEX_NAME : indexName;
    }
}
