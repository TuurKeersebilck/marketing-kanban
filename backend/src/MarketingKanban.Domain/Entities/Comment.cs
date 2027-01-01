namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A comment on a ticket (business-rules#Comments). The body is rich text (a smaller subset than the
/// description), sanitized on the server before it is stored. Kept when the ticket is archived, removed
/// with the ticket. Its author edits and deletes it; Board Admins can delete any.
/// </summary>
public class Comment : IDeletable
{
    /// <summary>Characters of sanitized HTML.</summary>
    public const int MaxBodyLength = 10_000;

    public Guid Id { get; set; }
    public Guid TicketId { get; set; }
    public Guid AuthorId { get; set; }
    public string Body { get; set; } = "";

    /// <summary>The words of <see cref="Body"/> without markup, for search (#259). Written with it (CommentBody.SetBody), never sent whole.</summary>
    public string? BodyText { get; set; }
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>The last time the author changed the text; null when it never was.</summary>
    public DateTimeOffset? EditedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// Everyone this comment has notified of a mention (#94), so an edit notifies only people newly
    /// mentioned and mails nobody twice, also after a mention is taken out and put back. Taken out before
    /// the email went (#216), they weren't told: they leave this list.
    /// </summary>
    public List<Guid> NotifiedMentions { get; set; } = [];

    public Ticket Ticket { get; set; } = null!;
    public User Author { get; set; } = null!;
}
