#nullable enable

using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Kentico.Xperience.Lucene.Core.Indexing;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DancingGoat.Search;

/// <summary>
/// Lets an external caller (a deployment pipeline, a scheduled job, the browser tests) rebuild a Lucene index.
/// The caller sends the index's Rebuild Hook value, set in the index configuration in the administration.
/// </summary>
/// <remarks>
/// The rebuild clears the published index first, so searches return no results until the new generation
/// is published by the indexing queue.
/// </remarks>
public static class DancingGoatSearchRebuildHookEndpoint
{
    public const string ROUTE = "/api/lucene/indexes/{indexName}/rebuild";
    public const string HEADER_NAME = "X-Lucene-Rebuild-Hook";

    public static IEndpointRouteBuilder MapDancingGoatSearchRebuildHook(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(ROUTE, RebuildIndex).DisableAntiforgery();

        return endpoints;
    }

    private static async Task<IResult> RebuildIndex(
        string indexName,
        HttpRequest request,
        ILuceneConfigurationStorageService configurationStorageService,
        ILuceneClient luceneClient)
    {
        // A missing index and a wrong secret get the same response, so callers cannot probe for index names
        var index = await configurationStorageService.GetIndexDataOrNullAsync(indexName);
        string providedHook = request.Headers[HEADER_NAME].ToString();
        if (index is null || string.IsNullOrEmpty(index.RebuildHook) || !HooksMatch(index.RebuildHook, providedHook))
        {
            return Results.Unauthorized();
        }

        // Not tied to the request: a client disconnect must not stop a rebuild half way through
        await luceneClient.Rebuild(index.IndexName, CancellationToken.None);

        return Results.Accepted();
    }

    private static bool HooksMatch(string expected, string provided) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(provided));
}
