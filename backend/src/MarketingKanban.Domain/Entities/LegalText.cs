namespace MarketingKanban.Domain.Entities;

public enum LegalTextKind { Privacy, Terms }

/// <summary>
/// The privacy notice or the terms of use of this installation, written by a Workspace Admin (#239). Public: anyone can
/// read it at /privacy or /terms. No row means there is none, and then nothing links to it.
/// </summary>
public class LegalText
{
    public const int MaxLength = 100_000;

    public LegalTextKind Kind { get; set; }
    /// <summary>Sanitized HTML: headings, lists, links and text formatting.</summary>
    public string Body { get; set; } = "";
    /// <summary>Shown on the page. Saving the same text again doesn't change it.</summary>
    public DateTimeOffset ChangedAt { get; set; }
}
