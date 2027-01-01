using System.Net;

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

    /// <summary>Text as it was typed, as HTML: only its line breaks are kept.</summary>
    static string Plain(string text) => WebUtility.HtmlEncode(text.ReplaceLineEndings("\n")).Replace("\n", "<br>");
}
