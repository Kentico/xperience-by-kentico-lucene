using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using AngleSharp.Dom;
using AngleSharp.Html.Parser;

using CMS.ContentEngine;
using CMS.DataEngine;
using CMS.FormEngine;
using CMS.Helpers;

using DancingGoat.Models;

using Kentico.Content.Web.Mvc;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Resolves the AI origin of the content item asset images placed in rich text from the <see cref="Image"/> content items
/// the images come from.
/// </summary>
public sealed partial class AiRichTextImageResolver : IAiRichTextImageResolver
{
    private const string CONTENT_ASSET_PATH = "getContentAsset/";
    private const int FIELD_NAMES_CACHE_MINUTES = 60;

    private readonly IContentRetriever contentRetriever;
    private readonly IProgressiveCache cache;
    private readonly ICacheDependencyBuilderFactory cacheDependencyBuilderFactory;
    private readonly IInfoProvider<ContentLanguageInfo> contentLanguageInfoProvider;


    /// <summary>
    /// Creates an instance of <see cref="AiRichTextImageResolver"/> class.
    /// </summary>
    /// <param name="contentRetriever">Content retriever loading the content items of the images.</param>
    /// <param name="cache">Cache of the field names of content types.</param>
    /// <param name="cacheDependencyBuilderFactory">Factory of cache dependency builders.</param>
    /// <param name="contentLanguageInfoProvider">Provider of the content languages the image addresses can name.</param>
    public AiRichTextImageResolver(
        IContentRetriever contentRetriever,
        IProgressiveCache cache,
        ICacheDependencyBuilderFactory cacheDependencyBuilderFactory,
        IInfoProvider<ContentLanguageInfo> contentLanguageInfoProvider)
    {
        this.contentRetriever = contentRetriever;
        this.cache = cache;
        this.cacheDependencyBuilderFactory = cacheDependencyBuilderFactory;
        this.contentLanguageInfoProvider = contentLanguageInfoProvider;
    }


    /// <inheritdoc/>
    public Task<IReadOnlyList<RichTextImageTag>> Resolve(string html, CancellationToken cancellationToken)
    {
        return Resolve(html, null, null, cancellationToken);
    }


    /// <inheritdoc/>
    public Task<IReadOnlyList<RichTextImageTag>> ResolvePublished(string html, string defaultLanguageName, CancellationToken cancellationToken)
    {
        return Resolve(html, defaultLanguageName, false, cancellationToken);
    }


    private async Task<IReadOnlyList<RichTextImageTag>> Resolve(string html, string defaultLanguageName, bool? isForPreview, CancellationToken cancellationToken)
    {
        var imageTags = GetImageTags(html).ToList();
        if (imageTags.Count == 0)
        {
            return [];
        }

        var origins = new Dictionary<(Guid ContentItemGuid, Guid FieldGuid, string LanguageName), AiProvenanceOrigin>();

        foreach (var imageKeysOfLanguage in imageTags.Select(tag => tag.Key).Distinct().GroupBy(key => key.LanguageName))
        {
            if (await IsExistingLanguage(imageKeysOfLanguage.Key, cancellationToken))
            {
                await ResolveLanguage(imageKeysOfLanguage.Key ?? defaultLanguageName, isForPreview, imageKeysOfLanguage, origins, cancellationToken);
            }
        }

        var markedImageTags = new List<RichTextImageTag>();

        foreach (var tag in imageTags)
        {
            if (origins.TryGetValue(tag.Key, out var origin))
            {
                markedImageTags.Add(new RichTextImageTag(tag.Index, tag.Length, tag.Element, origin));
            }
        }

        return markedImageTags;
    }


    private async Task<bool> IsExistingLanguage(string languageName, CancellationToken cancellationToken)
    {
        if (languageName is null)
        {
            return true;
        }

        return await contentLanguageInfoProvider.GetAsync(languageName, cancellationToken) is not null;
    }


    private async Task ResolveLanguage(
        string languageName,
        bool? isForPreview,
        IEnumerable<(Guid ContentItemGuid, Guid FieldGuid, string LanguageName)> imageKeys,
        Dictionary<(Guid ContentItemGuid, Guid FieldGuid, string LanguageName), AiProvenanceOrigin> origins,
        CancellationToken cancellationToken)
    {
        var items = await contentRetriever.RetrieveContentByGuids<Image>(
            imageKeys.Select(key => key.ContentItemGuid).Distinct().ToList(),
            new RetrieveContentParameters { LanguageName = languageName, IsForPreview = isForPreview },
            query => query.WithAiProvenance(),
            new RetrievalCacheSettings($"AiRichTextImages|{languageName}"),
            cancellationToken);

        var itemsByGuid = items.ToDictionary(item => item.SystemFields.ContentItemGUID);

        foreach (var key in imageKeys)
        {
            if (!itemsByGuid.TryGetValue(key.ContentItemGuid, out var item))
            {
                continue;
            }

            if (!GetFieldNames(item.SystemFields.ContentItemContentTypeID).TryGetValue(key.FieldGuid, out var fieldName))
            {
                continue;
            }

            var origin = item.GetAiProvenanceOrigin(fieldName);
            if (origin is AiProvenanceOrigin.AiGenerated or AiProvenanceOrigin.AiModified)
            {
                origins[key] = origin;
            }
        }
    }


    /// <summary>
    /// Finds the content item asset image tags in the rich text. Each tag is parsed on its own, so the rich text around
    /// the tags is never re-serialized.
    /// </summary>
    private static IEnumerable<(int Index, int Length, IElement Element, (Guid ContentItemGuid, Guid FieldGuid, string LanguageName) Key)> GetImageTags(string html)
    {
        if (string.IsNullOrEmpty(html) || !html.Contains(CONTENT_ASSET_PATH, StringComparison.OrdinalIgnoreCase))
        {
            yield break;
        }

        var parser = new HtmlParser();

        foreach (Match match in ImageTagRegex().Matches(html))
        {
            var image = parser.ParseDocument(match.Value).QuerySelector("img");
            if (image is not null && TryGetImageKey(image.GetAttribute("src"), out var key))
            {
                yield return (match.Index, match.Length, image, key);
            }
        }
    }


    /// <summary>
    /// Gets the content item, the asset field and the language identifying a content item asset image from the image source URL.
    /// The language is <see langword="null"/> when the URL names none.
    /// </summary>
    private static bool TryGetImageKey(string source, out (Guid ContentItemGuid, Guid FieldGuid, string LanguageName) key)
    {
        key = default;

        if (string.IsNullOrEmpty(source))
        {
            return false;
        }

        var match = ContentAssetRegex().Match(source);
        if (!match.Success
            || !Guid.TryParse(match.Groups["ContentItemGuid"].Value, out var contentItemGuid)
            || !Guid.TryParse(match.Groups["FieldGuid"].Value, out var fieldGuid))
        {
            return false;
        }

        var language = LanguageRegex().Match(source);

        key = (contentItemGuid, fieldGuid, language.Success ? Uri.UnescapeDataString(language.Groups["LanguageName"].Value) : null);

        return true;
    }


    private Dictionary<Guid, string> GetFieldNames(int contentTypeId)
    {
        return cache.Load(cacheSettings =>
        {
            cacheSettings.CacheDependency = cacheDependencyBuilderFactory.Create()
                .ForInfoObjects<DataClassInfo>()
                .All()
                .Builder()
                .Build();

            var dataClass = DataClassInfoProvider.GetDataClassInfo(contentTypeId);
            if (dataClass is null)
            {
                return [];
            }

            return new FormInfo(dataClass.ClassFormDefinition)
                .GetFields<FormFieldInfo>()
                .ToDictionary(field => field.Guid, field => field.Name);
        }, new CacheSettings(FIELD_NAMES_CACHE_MINUTES, nameof(AiRichTextImageResolver), nameof(GetFieldNames), contentTypeId));
    }


    [GeneratedRegex("getContentAsset/(?<ContentItemGuid>[0-9a-fA-F-]{36})/(?<FieldGuid>[0-9a-fA-F-]{36})/", RegexOptions.IgnoreCase)]
    private static partial Regex ContentAssetRegex();


    [GeneratedRegex("[?&]language=(?<LanguageName>[^&#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LanguageRegex();


    // A quoted attribute value may contain ">", so the quotes are followed to the real end of the tag.
    [GeneratedRegex("""<img\b(?:[^>"']|"[^"]*"|'[^']*')*>""", RegexOptions.IgnoreCase)]
    private static partial Regex ImageTagRegex();
}
