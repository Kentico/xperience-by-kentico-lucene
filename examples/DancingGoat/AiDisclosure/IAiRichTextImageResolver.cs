using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace DancingGoat.AiDisclosure;

/// <summary>
/// Resolves the AI origin of the content item asset images placed in rich text.
/// </summary>
public interface IAiRichTextImageResolver
{
    /// <summary>
    /// Finds the content item asset images in the given rich text that are marked as AI generated or AI modified and
    /// returns their tags in the order they appear in the rich text, each with its AI origin.
    /// </summary>
    /// <param name="html">Rich text HTML.</param>
    /// <param name="cancellationToken">Cancellation instruction.</param>
    Task<IReadOnlyList<RichTextImageTag>> Resolve(string html, CancellationToken cancellationToken);


    /// <summary>
    /// Finds the content item asset images in the given rich text whose published version is marked as AI generated or
    /// AI modified, as <see cref="Resolve"/> does. For rich text rendered outside a website request, such as in an email.
    /// </summary>
    /// <param name="html">Rich text HTML.</param>
    /// <param name="defaultLanguageName">Name of the language of the images whose address names none.</param>
    /// <param name="cancellationToken">Cancellation instruction.</param>
    Task<IReadOnlyList<RichTextImageTag>> ResolvePublished(string html, string defaultLanguageName, CancellationToken cancellationToken);
}
