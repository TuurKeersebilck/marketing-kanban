namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Markdown from another tool (#255) as HTML with the markup a description knows. Not safe by itself: it still goes through
/// <see cref="IDescriptionSanitizer"/> like any other text.
/// </summary>
public interface IMarkdownToHtml
{
    /// <summary>HTML inside the text is text. An image becomes a link to it: the app only shows its own.</summary>
    /// <param name="forComment">Comments have no headings: each becomes a bold line of its own.</param>
    string Convert(string markdown, bool forComment = false);

    /// <summary>
    /// Text as it was typed, as HTML: only its line breaks are kept. As long as the sanitizer makes it, so what fits can be
    /// measured: an accent or an emoji stays itself.
    /// </summary>
    static string Plain(string text) => text.ReplaceLineEndings("\n")
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\u00a0", "&nbsp;").Replace("\n", "<br>");
}
