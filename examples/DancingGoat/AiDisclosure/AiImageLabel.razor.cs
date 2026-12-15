using CMS.ContentEngine;
using CMS.Core;

using Microsoft.AspNetCore.Components;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Renders the AI generated / AI modified label of an image shown to email recipients. The label stands alone, without a caption,
/// centered under the image it follows. Renders nothing when the image is not marked.
/// </summary>
/// <example>
/// <code>
/// &lt;mj-image src="@Url" /&gt;
/// &lt;AiImageLabel Origin="@image.GetAiProvenanceOrigin(nameof(Image.ImageFile))" /&gt;
/// </code>
/// </example>
public partial class AiImageLabel : ComponentBase
{
    /// <summary>
    /// AI origin of the image the label follows.
    /// </summary>
    [Parameter]
    public AiProvenanceOrigin Origin { get; set; }


    /// <summary>
    /// Localization service resolving the DancingGoat resource strings.
    /// </summary>
    [Inject]
    private ILocalizationService LocalizationService { get; set; }


    private AiEmailLabel Label => AiEmailLabel.CreateForImage(Origin, LocalizationService);
}
