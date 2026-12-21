namespace MarketingKanban.Domain.Entities;

/// <summary>
/// One AI assistant a user connected (#156): the approval, its tokens and what it may do. Starts at the
/// approval with only a one-time code; exchanging that code gives it tokens. Codes and tokens are stored
/// only as SHA-256 hashes. Deleting the row ends the connection at once.
/// </summary>
public class McpConnection
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    /// <summary>What the client calls itself. Self-declared, so always shown next to <see cref="RedirectHost"/>.</summary>
    public string ClientName { get; set; } = "";

    /// <summary>Where the approval was sent: the one thing about a client that can't be made up.</summary>
    public string RedirectHost { get; set; } = "";

    /// <summary>False: the assistant can only read.</summary>
    public bool CanWrite { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>Hash of the client id: a code or refresh token only works for the client it was given to.</summary>
    public string ClientIdHash { get; set; } = "";

    // The one-time code, until it is exchanged.
    public string? CodeHash { get; set; }
    public string? CodeChallenge { get; set; }
    public string? RedirectUri { get; set; }
    public DateTimeOffset? CodeExpiresAt { get; set; }

    public string? AccessTokenHash { get; set; }
    public DateTimeOffset? AccessExpiresAt { get; set; }
    public string? RefreshTokenHash { get; set; }
    public DateTimeOffset? RefreshExpiresAt { get; set; }

    /// <summary>The refresh token before the current one: seeing it again later means it was copied.</summary>
    public string? PreviousRefreshTokenHash { get; set; }
    public DateTimeOffset? RefreshedAt { get; set; }

    public User User { get; set; } = null!;
}

/// <summary>
/// What an assistant changed, and every call that failed, so its owner can see what happened. Successful
/// reads aren't kept. Holds no ticket content and no arguments besides the ticket's key.
/// </summary>
public class McpCall
{
    public Guid Id { get; set; }
    public Guid ConnectionId { get; set; }
    public DateTimeOffset At { get; set; }
    public string Tool { get; set; } = "";

    /// <summary>The ticket or board it was about, as the assistant gave it.</summary>
    public string? Target { get; set; }

    /// <summary>Null when it worked; else the message the assistant got.</summary>
    public string? Error { get; set; }

    public McpConnection Connection { get; set; } = null!;
}
