namespace MarketingKanban.Domain.Entities;

public enum EmailStatus
{
    Pending,
    Sent,
    /// <summary>Gave up after the maximum number of attempts.</summary>
    Failed,
    /// <summary>Not sent because the recipient's account is disabled when it was due.</summary>
    Skipped,
}

/// <summary>
/// One outgoing email in the outbox. Written in the same transaction as the change that causes it;
/// a background worker sends it, so a request never waits for SMTP and an outage loses nothing.
/// </summary>
public class EmailMessage
{
    public Guid Id { get; set; }

    /// <summary>Unique: the same event can't queue the same mail twice (e.g. "invite:{inviteId}:{tokenId}").</summary>
    public string DedupeKey { get; set; } = "";

    public string To { get; set; } = "";
    public string Subject { get; set; } = "";

    /// <summary>Both bodies are empty once the status isn't Pending anymore: they hold links that let someone in (#233).</summary>
    public string HtmlBody { get; set; } = "";
    public string TextBody { get; set; } = "";

    public EmailStatus Status { get; set; } = EmailStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SentAt { get; set; }
}
