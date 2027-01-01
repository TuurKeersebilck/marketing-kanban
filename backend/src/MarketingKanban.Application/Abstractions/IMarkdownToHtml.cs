namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Markdown from another tool (#255) as HTML with the markup a description knows. Not safe by itself: it still goes through
/// <see cref="IDescriptionSanitizer"/> like any other text.
/// </summary>
public interface IMarkdownToHtml
{
    /// <summary>HTML inside the text is text. An image becomes a link to it: the app only shows its own.</summary>
    string Convert(string markdown);
}
