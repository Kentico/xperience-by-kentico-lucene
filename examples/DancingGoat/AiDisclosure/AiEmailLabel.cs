using CMS.ContentEngine;
using CMS.Core;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Image of the AI generated / AI modified label shown in emails (<c>wwwroot/Content/Images/AiLabels</c>).
/// </summary>
/// <param name="ImagePath">Path of the label image.</param>
/// <param name="Width">Width of the label image in pixels.</param>
/// <param name="Text">Alternative text of the label image.</param>
internal sealed record AiEmailLabel(string ImagePath, int Width, string Text)
{
    /// <summary>
    /// Height of the label image in pixels.
    /// </summary>
    public const int HEIGHT = 22;

    private const string LABELS_PATH = "~/Content/Images/AiLabels/";


    /// <summary>
    /// Gets the label shown next to a caption for the given AI origin, or <see langword="null"/> when the origin is not marked.
    /// Its alternative text is the text of the label, which the caption explains.
    /// </summary>
    /// <param name="origin">AI origin of the labelled content.</param>
    /// <param name="localizationService">Localization service resolving the DancingGoat resource strings.</param>
    public static AiEmailLabel Create(AiProvenanceOrigin origin, ILocalizationService localizationService) =>
        Create(origin, localizationService, "label");


    /// <summary>
    /// Gets the label standing alone under an image for the given AI origin, or <see langword="null"/> when the origin is not marked.
    /// Its alternative text says what the label discloses, because no caption does.
    /// </summary>
    /// <param name="origin">AI origin of the labelled image.</param>
    /// <param name="localizationService">Localization service resolving the DancingGoat resource strings.</param>
    public static AiEmailLabel CreateForImage(AiProvenanceOrigin origin, ILocalizationService localizationService) =>
        Create(origin, localizationService, "imagealternativetext");


    private static AiEmailLabel Create(AiProvenanceOrigin origin, ILocalizationService localizationService, string textResourceSuffix) => origin switch
    {
        AiProvenanceOrigin.AiGenerated => new AiEmailLabel(
            $"{LABELS_PATH}ai-generated.png",
            114,
            localizationService.GetString($"dancinggoat.aidisclosure.aigenerated.{textResourceSuffix}")),
        AiProvenanceOrigin.AiModified => new AiEmailLabel(
            $"{LABELS_PATH}ai-modified.png",
            102,
            localizationService.GetString($"dancinggoat.aidisclosure.aimodified.{textResourceSuffix}")),
        _ => null
    };
}
