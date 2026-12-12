namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Cleans a ticket description or a comment (Tiptap HTML) against an allowlist before it is stored (security#Rich text).
/// Never trust the client's own cleaning.
/// </summary>
public interface IDescriptionSanitizer
{
    /// <summary>
    /// The allowed markup only; images only when they point at an attachment of <paramref name="boardId"/>.
    /// Null for no content (empty paragraphs and whitespace).
    /// </summary>
    string? Sanitize(string? html, Guid boardId);

    /// <summary>
    /// A comment: paragraphs, bold/italic/underline/strike, code, quotes, lists and links. No headings,
    /// checklists or images. Null for no content.
    /// </summary>
    string? SanitizeComment(string? html);

    /// <summary>The words of a sanitized description, blocks separated by a space, for search. Null for none.</summary>
    string? PlainText(string? html);

    /// <summary>Checklist items of a sanitized description, and how many are ticked.</summary>
    (int Total, int Done) Checklist(string? html);
}
