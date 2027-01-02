namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Cleans a ticket description or a comment (Tiptap HTML) against an allowlist before it is stored (security#Rich text).
/// Never trust the client's own cleaning.
/// </summary>
public interface IDescriptionSanitizer
{
    /// <summary>
    /// Whether text is HTML: it has a tag that a description (or a comment, which holds fewer) can show. "Press &lt;Enter&gt;" and
    /// "Jan &lt;jan@example.com&gt;" aren't (#220).
    /// </summary>
    bool IsHtml(string text, bool forComment = false);

    /// <summary>
    /// The allowed markup only; images only when they point at an attachment of <paramref name="boardId"/>.
    /// Null for no content (empty paragraphs and whitespace).
    /// </summary>
    string? Sanitize(string? html, Guid boardId);

    /// <summary>A description template (#192): the markup of a description, without images. Null for no content.</summary>
    string? SanitizeTemplate(string? html);

    /// <summary>
    /// A sanitized description with nothing ticked in its checklists, for a copy of the ticket (#258). Never longer than it
    /// was: a description can be as long as is allowed.
    /// </summary>
    string? Untick(string? html);

    /// <summary>
    /// A comment: paragraphs, bold/italic/underline/strike, code, quotes, lists, links and mentions
    /// (<c>&lt;span data-type="mention" data-id="…"&gt;</c>). No headings, checklists or images. Null for no content.
    /// </summary>
    string? SanitizeComment(string? html);

    /// <summary>
    /// The privacy notice or the terms (#239): headings, text formatting, quotes, lists, links and rules. No images or
    /// checklists. Null for no content.
    /// </summary>
    string? SanitizeLegalText(string? html);

    /// <summary>The user ids of the mentions in a sanitized comment (#94), each once, in order.</summary>
    IReadOnlyList<Guid> MentionIds(string html);

    /// <summary>
    /// A sanitized comment with each mention of someone in <paramref name="names"/> written as "@Name" (the
    /// name of now, whatever the client sent), and every other mention turned back into its plain text.
    /// </summary>
    string ResolveMentions(string html, IReadOnlyDictionary<Guid, string> names);

    /// <summary>A sanitized comment with the mentions of this one person written as "@Name", and the others left as they are (#240).</summary>
    string RenameMention(string html, Guid userId, string name);

    /// <summary>The words of a sanitized description or comment, blocks separated by a space, for search. Null for none.</summary>
    string? PlainText(string? html);

    /// <summary>Checklist items of a sanitized description, and how many are ticked.</summary>
    (int Total, int Done) Checklist(string? html);
}
