using System.Threading.Tasks;

using CMS.ContentEngine;
using CMS.Core;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Wraps a field shown to website visitors in an AI scope: the AI origin label with a caption, and the field itself.
/// For text, the label is a toggle that underlines the text of the field; for an image, it is a plain mark on the
/// picture. Renders only the field when it is not marked.
/// </summary>
/// <remarks>
/// The markup is rendered by the <c>_AiScope</c> partial view.
/// </remarks>
/// <example>
/// <code>
/// &lt;ai-scope origin="@Model.GetAiProvenanceOrigin(nameof(ArticlePage.ArticlePageText))"&gt;
///     &lt;div class="prose"&gt;@Model.Text&lt;/div&gt;
/// &lt;/ai-scope&gt;
/// </code>
/// </example>
[HtmlTargetElement("ai-scope")]
public sealed class AiScopeTagHelper : TagHelper
{
    private readonly ILocalizationService localizationService;
    private readonly IHtmlHelper htmlHelper;


    /// <summary>
    /// Creates an instance of <see cref="AiScopeTagHelper"/> class.
    /// </summary>
    /// <param name="localizationService">Localization service resolving the DancingGoat resource strings.</param>
    /// <param name="htmlHelper">HTML helper rendering the partial view.</param>
    public AiScopeTagHelper(ILocalizationService localizationService, IHtmlHelper htmlHelper)
    {
        this.localizationService = localizationService;
        this.htmlHelper = htmlHelper;
    }


    /// <summary>
    /// AI origin of the wrapped field.
    /// </summary>
    public AiProvenanceOrigin Origin { get; set; }


    /// <summary>
    /// Renders the scope for a dark surface, such as the story band.
    /// </summary>
    public bool OnDarkSurface { get; set; }


    /// <summary>
    /// Kind of content the scope discloses. Defaults to <see cref="AiScopeSubject.Text"/>, whose label is a toggle
    /// above the text with a caption; the label of an <see cref="AiScopeSubject.Image"/> is a plain mark on the picture.
    /// </summary>
    public AiScopeSubject Subject { get; set; } = AiScopeSubject.Text;


    /// <summary>
    /// Context of the view the tag helper is rendered in.
    /// </summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; }


    /// <inheritdoc/>
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;

        if (Origin is not (AiProvenanceOrigin.AiGenerated or AiProvenanceOrigin.AiModified))
        {
            return;
        }

        var model = CreateViewModel(
            localizationService,
            Origin,
            Subject,
            $"ai-scope-{context.UniqueId}",
            OnDarkSurface,
            await output.GetChildContentAsync());

        ((IViewContextAware)htmlHelper).Contextualize(ViewContext);
        output.Content.SetHtmlContent(await htmlHelper.PartialAsync("_AiScope", model));
    }


    internal static AiScopeViewModel CreateViewModel(
        ILocalizationService localizationService,
        AiProvenanceOrigin origin,
        AiScopeSubject subject,
        string bodyId,
        bool onDarkSurface,
        IHtmlContent content)
    {
        var isGenerated = origin == AiProvenanceOrigin.AiGenerated;
        var labelFileName = isGenerated ? "ai-generated" : "ai-modified";
        var labelWidth = isGenerated ? 114 : 102;
        var caption = subject == AiScopeSubject.Text ? GetResourceString(localizationService, origin, "caption") : null;

        return new AiScopeViewModel(
            labelFileName,
            labelWidth,
            GetResourceString(localizationService, origin, "label"),
            caption,
            bodyId,
            onDarkSurface,
            subject,
            content);
    }


    private static string GetResourceString(ILocalizationService localizationService, AiProvenanceOrigin origin, string suffix) =>
        localizationService.GetString($"dancinggoat.aidisclosure.{origin.ToString().ToLowerInvariant()}.{suffix}");
}
