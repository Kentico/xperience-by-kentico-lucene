using AngleSharp.Dom;

using CMS.ContentEngine;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// A content item asset image tag found in rich text that is marked as AI generated or AI modified, with its place in the source.
/// </summary>
/// <param name="Index">Position of the tag in the rich text.</param>
/// <param name="Length">Length of the tag in the rich text.</param>
/// <param name="Element">The parsed image element.</param>
/// <param name="Origin">AI origin of the image.</param>
public sealed record RichTextImageTag(int Index, int Length, IElement Element, AiProvenanceOrigin Origin);
