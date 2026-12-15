using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;

using CMS.Core;

using Microsoft.AspNetCore.Components;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Renders rich text shown to email recipients and puts the AI label under every content item asset image in it that is marked
/// as AI generated or AI modified. Email counterpart of the <c>ai-rich-text</c> tag helper on the website. The rich text around
/// the marked images is rendered unchanged.
/// </summary>
/// <example>
/// <code>
/// &lt;mj-text&gt;
///     &lt;AiRichText Html="@Properties.Text" LanguageName="@EmailContext.LanguageName" /&gt;
/// &lt;/mj-text&gt;
/// </code>
/// </example>
public partial class AiRichText : ComponentBase
{
    private string labelledHtml = string.Empty;


    /// <summary>
    /// Rich text HTML to render.
    /// </summary>
    [Parameter]
    public string Html { get; set; }


    /// <summary>
    /// Name of the email language, used for the images whose address names no language.
    /// </summary>
    [Parameter]
    public string LanguageName { get; set; }


    /// <summary>
    /// Resolver of the AI origin of the images in the rich text.
    /// </summary>
    [Inject]
    private IAiRichTextImageResolver ImageResolver { get; set; }


    /// <summary>
    /// Localization service resolving the DancingGoat resource strings.
    /// </summary>
    [Inject]
    private ILocalizationService LocalizationService { get; set; }


    /// <inheritdoc/>
    protected override async Task OnParametersSetAsync()
    {
        labelledHtml = await GetLabelledHtml();
    }


    private async Task<string> GetLabelledHtml()
    {
        if (string.IsNullOrEmpty(Html))
        {
            return string.Empty;
        }

        var markedImageTags = await ImageResolver.ResolvePublished(Html, LanguageName, CancellationToken.None);
        if (markedImageTags.Count == 0)
        {
            return Html;
        }

        // The marked image tags are replaced in the source text, so the rest of the rich text stays as it was saved.
        var result = new StringBuilder(Html.Length);
        var position = 0;

        foreach (var tag in markedImageTags)
        {
            result.Append(Html, position, tag.Index - position);
            AppendLabelledImage(result, tag);
            position = tag.Index + tag.Length;
        }

        result.Append(Html, position, Html.Length - position);

        return result.ToString();
    }


    private void AppendLabelledImage(StringBuilder result, RichTextImageTag tag)
    {
        var label = AiEmailLabel.CreateForImage(tag.Origin, LocalizationService);
        var encoder = HtmlEncoder.Default;

        // Inline markup, so the labelled image stays valid inside a paragraph of the rich text.
        result.Append("<span style=\"display: inline-block; max-width: 100%; text-align: center;\">");
        result.Append(Html, tag.Index, tag.Length);
        result.Append($"<img src=\"{encoder.Encode(label.ImagePath)}\" width=\"{label.Width}\" height=\"{AiEmailLabel.HEIGHT}\" alt=\"{encoder.Encode(label.Text)}\"");
        // The image above sits on a text line, which leaves about 4px under it, so the top margin is 6px to keep the 10px gap of the image widget.
        result.Append(" style=\"display: block; margin: 6px auto 20px; border: 0; outline: none; text-decoration: none;\" />");
        result.Append("</span>");
    }
}
