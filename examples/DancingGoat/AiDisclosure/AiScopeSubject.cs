namespace DancingGoat.AiDisclosure;

/// <summary>
/// Kind of content the AI scope discloses, which decides the caption wording and what pressing the label highlights.
/// </summary>
public enum AiScopeSubject
{
    /// <summary>
    /// Text, such as a title, a summary or a body. Pressing the label underlines it.
    /// </summary>
    Text,


    /// <summary>
    /// An image. The label sits on it and is a plain mark, not a toggle.
    /// </summary>
    Image,
}
