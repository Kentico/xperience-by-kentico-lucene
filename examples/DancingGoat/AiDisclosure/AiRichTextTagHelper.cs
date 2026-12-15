using System.Collections.Generic;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using AngleSharp.Dom;

using CMS.Core;
using CMS.IO;

using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Renders rich text and puts the AI label on every content item asset image in it that is marked as AI generated
/// or AI modified. The rich text around the marked images is rendered unchanged.
/// </summary>
/// <remarks>
/// Each marked image is wrapped by the <c>_AiRichTextImage</c> partial view.
/// </remarks>
/// <example>
/// <code>
/// &lt;ai-rich-text html="@Model.Text" /&gt;
/// </code>
/// </example>
[HtmlTargetElement("ai-rich-text", TagStructure = TagStructure.WithoutEndTag)]
public sealed class AiRichTextTagHelper : TagHelper
{
    private const string ALIGN_CLASS_KEY = "AlignClass";

    private readonly IAiRichTextImageResolver imageResolver;
    private readonly ILocalizationService localizationService;
    private readonly IHtmlHelper htmlHelper;


    /// <summary>
    /// Creates an instance of <see cref="AiRichTextTagHelper"/> class.
    /// </summary>
    /// <param name="imageResolver">Resolver of the AI origin of the images in the rich text.</param>
    /// <param name="localizationService">Localization service resolving the DancingGoat resource strings.</param>
    /// <param name="htmlHelper">HTML helper rendering the partial view.</param>
    public AiRichTextTagHelper(IAiRichTextImageResolver imageResolver, ILocalizationService localizationService, IHtmlHelper htmlHelper)
    {
        this.imageResolver = imageResolver;
        this.localizationService = localizationService;
        this.htmlHelper = htmlHelper;
    }


    /// <summary>
    /// Rich text HTML to render.
    /// </summary>
    [HtmlAttributeName("html")]
    public string Html { get; set; }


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

        if (string.IsNullOrEmpty(Html))
        {
            return;
        }

        var markedImageTags = await imageResolver.Resolve(Html, ViewContext.HttpContext.RequestAborted);
        if (markedImageTags.Count == 0)
        {
            output.Content.SetHtmlContent(new HtmlString(Html));
            return;
        }

        ((IViewContextAware)htmlHelper).Contextualize(ViewContext);

        // The marked image tags are replaced in the source text, so the rest of the rich text stays as it was saved.
        var result = new StringBuilder(Html.Length);
        var position = 0;

        foreach (var tag in markedImageTags)
        {
            result.Append(Html, position, tag.Index - position);
            result.Append(await RenderLabelledImage(context, tag));
            position = tag.Index + tag.Length;
        }

        result.Append(Html, position, Html.Length - position);

        output.Content.SetHtmlContent(new HtmlString(result.ToString()));
    }


    private async Task<string> RenderLabelledImage(TagHelperContext context, RichTextImageTag tag)
    {
        var model = AiScopeTagHelper.CreateViewModel(
            localizationService,
            tag.Origin,
            AiScopeSubject.Image,
            $"ai-scope-{context.UniqueId}-{tag.Index}",
            false,
            new HtmlString(Html.Substring(tag.Index, tag.Length)));

        var viewData = new ViewDataDictionary(ViewContext.ViewData)
        {
            [ALIGN_CLASS_KEY] = GetAlignClass(tag.Element),
        };

        var rendered = await htmlHelper.PartialAsync("_AiRichTextImage", model, viewData);

        using var writer = new StringWriter();
        rendered.WriteTo(writer, HtmlEncoder.Default);

        return writer.ToString();
    }


    /// <summary>
    /// Maps the editor alignment of the image to the classes of its wrapper. The editor aligns a block image ("break text")
    /// by its margins and floats only an inline image ("inline text"), so the wrapper does the same.
    /// </summary>
    private static string GetAlignClass(IElement image)
    {
        var isBlock = image.ClassList.Contains("fr-dib");
        var isLeft = image.ClassList.Contains("fr-fil");
        var isRight = image.ClassList.Contains("fr-fir");

        var classes = new List<string>();

        if (isBlock)
        {
            classes.Add("ai-scope-block");
        }

        if (isLeft)
        {
            var leftClass = isBlock ? "ai-scope-block-left" : "ai-scope-left";
            classes.Add(leftClass);
        }

        if (isRight)
        {
            var rightClass = isBlock ? "ai-scope-block-right" : "ai-scope-right";
            classes.Add(rightClass);
        }

        return string.Join(" ", classes);
    }
}
