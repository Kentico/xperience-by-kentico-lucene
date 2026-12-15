#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

using CMS.ContentEngine;

using Kentico.Xperience.Lucene.Core;
using Kentico.Xperience.Lucene.Core.Indexing;
using Kentico.Xperience.Lucene.Core.Search;

using Lucene.Net.Analysis;
using Lucene.Net.Documents;
using Lucene.Net.Facet;
using Lucene.Net.Index;
using Lucene.Net.Search;
using Lucene.Net.Search.Highlight;
using Lucene.Net.Util;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DancingGoat.Search;

public sealed class DancingGoatSearchService(
    ILuceneSearchService luceneSearchService,
    ILuceneIndexManager luceneIndexManager,
    IServiceProvider serviceProvider,
    ITaxonomyRetriever taxonomyRetriever,
    ILogger<DancingGoatSearchService> logger)
{
    private const int MAX_RESULTS = 1000;
    private const int MAX_PAGE_SIZE = 50;
    private const int MAX_FACET_VALUES = 50;
    private const int PHRASE_SLOP = 3;
    private const int SNIPPET_LENGTH = 240;
    private const string SNIPPET_ELLIPSIS = "…";

    private readonly ILuceneSearchService luceneSearchService = luceneSearchService;
    private readonly ILuceneIndexManager luceneIndexManager = luceneIndexManager;
    private readonly IServiceProvider serviceProvider = serviceProvider;
    private readonly ITaxonomyRetriever taxonomyRetriever = taxonomyRetriever;
    private readonly ILogger<DancingGoatSearchService> logger = logger;

    /// <param name="indexName">The searched index. Its indexing strategy provides the facets configuration.</param>
    /// <param name="filters">Selected taxonomy tag identifiers keyed by <see cref="DancingGoatSearchFacetDefinition.QueryParameter"/>.</param>
    /// <param name="includeAllLanguages">Whether documents of every language in the index are returned, not only <paramref name="languageName"/>.</param>
    /// <param name="includeSecuredItems">Whether pages that require authentication are returned (the visitor is signed in).</param>
    public async Task<DancingGoatSearchResponse> Search(
        string indexName,
        string? searchText,
        string languageName,
        IReadOnlyDictionary<string, string> filters,
        bool includeAllLanguages,
        bool includeSecuredItems,
        int pageSize = 10,
        int page = 1,
        string? contentType = null,
        string? sortBy = null,
        CancellationToken cancellationToken = default)
    {
        var taxonomyLabels = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var definition in DancingGoatSearchFacets.TAXONOMY_FACETS)
        {
            var taxonomy = await taxonomyRetriever.RetrieveTaxonomy(
                definition.TaxonomyName,
                languageName,
                cancellationToken);
            taxonomyLabels[definition.Dimension] = taxonomy.Tags.ToDictionary(
                tag => tag.Identifier.ToString("D"),
                tag => string.IsNullOrWhiteSpace(tag.Title) ? tag.Name : tag.Title,
                StringComparer.OrdinalIgnoreCase);
        }

        var index = luceneIndexManager.GetIndex(indexName);
        if (index is null)
        {
            logger.LogWarning(new EventId(0, "SEARCH_INDEX_MISSING"), "The {IndexName} index selected by the search page does not exist", indexName);
            return DancingGoatSearchResponse.Unavailable(searchText, pageSize, contentType);
        }

        var textQuery = GetTextQuery(searchText, index);
        var query = new BooleanQuery
        {
            { textQuery, Occur.MUST }
        };

        if (!includeAllLanguages)
        {
            query.Add(new TermQuery(new Term(BaseDocumentProperties.LANGUAGE_NAME, languageName)) { Boost = 0 }, Occur.MUST);
        }

        // Secured pages are in the index, so anonymous visitors must not see them in hits, snippets, or facet counts.
        if (!includeSecuredItems)
        {
            query.Add(
                new TermQuery(new Term(DancingGoatSearchIndexingStrategy.IS_SECURED_FIELD_NAME, DancingGoatSearchIndexingStrategy.NOT_SECURED_VALUE)) { Boost = 0 },
                Occur.MUST);
        }

        // A rebuild removes the published generation until the new one is published. The library then searches
        // an empty index, so tell visitors search is unavailable instead of showing "no results".
        if (index.StorageContext.TryGetPublishedIndex() is null)
        {
            return DancingGoatSearchResponse.Unavailable(searchText, pageSize, contentType);
        }

        try
        {
            return SearchIndex(index, query, textQuery, searchText, filters, taxonomyLabels, pageSize, page, contentType, sortBy);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning(new EventId(0, "SEARCH_UNAVAILABLE"), exception, "Search over the {IndexName} index failed for query '{Query}'", index.IndexName, searchText);
            return DancingGoatSearchResponse.Unavailable(searchText, pageSize, contentType);
        }
    }

    private DancingGoatSearchResponse SearchIndex(
        LuceneIndex index,
        BooleanQuery query,
        Query textQuery,
        string? searchText,
        IReadOnlyDictionary<string, string> filters,
        Dictionary<string, Dictionary<string, string>> taxonomyLabels,
        int pageSize,
        int page,
        string? contentType,
        string? sortBy) =>
        luceneSearchService.UseSearcherWithDrillSideways(
            index,
            (searcher, drillSideways) =>
            {
                // Drill sideways counts each selected dimension as if it were not selected, so facet
                // options reflect every other active filter while the hits reflect all of them.
                var drillDownQuery = GetDrillDownQuery(index, query, contentType, filters);
                var drillSidewaysResult = drillSideways.Search(
                    drillDownQuery,
                    filter: null,
                    after: null,
                    topN: MAX_RESULTS,
                    sort: GetSort(sortBy),
                    doDocScores: false,
                    doMaxScore: false);
                var topDocs = drillSidewaysResult.Hits;
                var facets = drillSidewaysResult.Facets;

                pageSize = Math.Clamp(pageSize, 1, MAX_PAGE_SIZE);
                var totalHits = Math.Min(topDocs.TotalHits, MAX_RESULTS);
                var totalPages = (int)Math.Ceiling((double)totalHits / pageSize);
                page = totalPages == 0 ? 1 : Math.Clamp(page, 1, totalPages);

                // Groups without matching documents are hidden (e.g. product facets when only articles match),
                // unless a value is selected in them so the selection can still be removed.
                var facetGroups = DancingGoatSearchFacets.TAXONOMY_FACETS
                    .Select(definition => GetFacetGroup(definition, filters.GetValueOrDefault(definition.QueryParameter), facets, taxonomyLabels[definition.Dimension]))
                    .Where(group => group.Options.Count > 0 || !string.IsNullOrWhiteSpace(group.SelectedValue))
                    .ToArray();

                var highlighter = CreateHighlighter(textQuery);
                var results = new LuceneSearchResultModel<DancingGoatSearchResultModel>
                {
                    Query = searchText ?? string.Empty,
                    Page = page,
                    PageSize = pageSize,
                    TotalHits = totalHits,
                    TotalPages = totalPages,
                    Facet = contentType,
                    Hits = topDocs.ScoreDocs
                        .Skip((page - 1) * pageSize)
                        .Take(pageSize)
                        .Select(hit => MapResult(searcher.Doc(hit.Doc), highlighter, index.LuceneAnalyzer))
                        .ToArray()
                };

                return new DancingGoatSearchResponse(results, facetGroups);
            });

    private static DancingGoatSearchFacetGroupViewModel GetFacetGroup(
        DancingGoatSearchFacetDefinition definition,
        string? selectedValue,
        Facets facets,
        IReadOnlyDictionary<string, string> labels)
    {
        var options = facets.GetTopChildren(MAX_FACET_VALUES, definition.Dimension)?.LabelValues ?? [];
        var facetOptions = options
            .Select(option => new DancingGoatSearchFacetOptionViewModel(
                option.Label,
                labels.GetValueOrDefault(option.Label, option.Label),
                (int)option.Value))
            .ToArray();

        return new DancingGoatSearchFacetGroupViewModel(
            definition.QueryParameter,
            definition.Label,
            selectedValue,
            definition.IsOpenByDefault,
            facetOptions);
    }

    private static Query GetTextQuery(string? searchText, LuceneIndex index)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return new MatchAllDocsQuery();
        }

        var queryBuilder = new QueryBuilder(index.LuceneAnalyzer);
        var query = new BooleanQuery();
        AddQuery(query, queryBuilder.CreatePhraseQuery(nameof(DancingGoatSearchResultModel.Title), searchText, PHRASE_SLOP), 5);
        AddQuery(query, queryBuilder.CreatePhraseQuery(DancingGoatSearchIndexingStrategy.CONTENT_FIELD_NAME, searchText, PHRASE_SLOP), 1);
        AddQuery(query, queryBuilder.CreateBooleanQuery(nameof(DancingGoatSearchResultModel.Title), searchText, Occur.SHOULD), 0.5f);
        AddQuery(query, queryBuilder.CreateBooleanQuery(DancingGoatSearchIndexingStrategy.CONTENT_FIELD_NAME, searchText, Occur.SHOULD), 0.1f);

        return query.GetClauses().Length == 0 ? new MatchAllDocsQuery() : query;
    }

    private DrillDownQuery GetDrillDownQuery(LuceneIndex index, Query query, string? contentType, IReadOnlyDictionary<string, string> filters)
    {
        var strategy = (ILuceneIndexingStrategy)serviceProvider.GetRequiredService(index.LuceneIndexingStrategyType);
        var drillDownQuery = new DrillDownQuery(strategy.FacetsConfigFactory() ?? new FacetsConfig(), query);

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            drillDownQuery.Add(DancingGoatSearchFacets.CONTENT_TYPE_DIMENSION, contentType);
        }

        foreach (var definition in DancingGoatSearchFacets.TAXONOMY_FACETS)
        {
            if (filters.TryGetValue(definition.QueryParameter, out var selectedValue) && !string.IsNullOrWhiteSpace(selectedValue))
            {
                drillDownQuery.Add(definition.Dimension, selectedValue);
            }
        }

        return drillDownQuery;
    }

    private static void AddQuery(BooleanQuery query, Query? textQueryPart, float boost)
    {
        if (textQueryPart is null)
        {
            return;
        }

        textQueryPart.Boost = boost;
        query.Add(textQueryPart, Occur.SHOULD);
    }

    private static Sort? GetSort(string? sortBy) =>
        sortBy switch
        {
            "a-z" => new Sort(new SortField(DancingGoatSearchIndexingStrategy.SORTABLE_TITLE_FIELD_NAME, SortFieldType.STRING)),
            "z-a" => new Sort(new SortField(DancingGoatSearchIndexingStrategy.SORTABLE_TITLE_FIELD_NAME, SortFieldType.STRING, true)),
            _ => null
        };

    private static Highlighter? CreateHighlighter(Query textQuery)
    {
        if (textQuery is MatchAllDocsQuery)
        {
            return null;
        }

        var scorer = new QueryScorer(textQuery, DancingGoatSearchIndexingStrategy.CONTENT_FIELD_NAME);
        return new Highlighter(new SimpleHTMLFormatter("<mark>", "</mark>"), new SimpleHTMLEncoder(), scorer)
        {
            TextFragmenter = new SimpleSpanFragmenter(scorer, SNIPPET_LENGTH)
        };
    }

    private static DancingGoatSearchResultModel MapResult(Document document, Highlighter? highlighter, Analyzer analyzer)
    {
        var content = document.Get(DancingGoatSearchIndexingStrategy.CONTENT_FIELD_NAME) ?? string.Empty;
        string? highlightedSnippet = null;
        if (highlighter is not null && !string.IsNullOrWhiteSpace(content))
        {
            highlightedSnippet = highlighter.GetBestFragment(analyzer, DancingGoatSearchIndexingStrategy.CONTENT_FIELD_NAME, content);
        }

        var snippetHtml = string.IsNullOrWhiteSpace(highlightedSnippet)
            ? WebUtility.HtmlEncode(GetFallbackSnippet(content))
            : highlightedSnippet.Trim();

        return new()
        {
            Title = document.Get(nameof(DancingGoatSearchResultModel.Title)),
            SnippetHtml = snippetHtml,
            Url = document.Get(nameof(DancingGoatSearchResultModel.Url)),
            ContentType = document.Get(nameof(DancingGoatSearchResultModel.ContentType)),
            IsSecured = document.Get(DancingGoatSearchIndexingStrategy.IS_SECURED_FIELD_NAME) == DancingGoatSearchIndexingStrategy.SECURED_VALUE
        };
    }

    private static string GetFallbackSnippet(string content)
    {
        if (content.Length <= SNIPPET_LENGTH)
        {
            return content;
        }

        var lastSpace = content.LastIndexOf(' ', SNIPPET_LENGTH);
        var length = lastSpace > 0 ? lastSpace : SNIPPET_LENGTH;

        return content[..length].TrimEnd(' ', ',', ';', ':', '.') + SNIPPET_ELLIPSIS;
    }
}
