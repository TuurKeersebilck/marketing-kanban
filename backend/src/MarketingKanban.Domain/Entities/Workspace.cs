namespace MarketingKanban.Domain.Entities;

/// <summary>
/// The one workspace of this instance (one instance = one company), always the row with
/// <see cref="SingletonId"/>, created by the migration. Read only what you need with a projection:
/// the logo bytes live in the same row.
/// </summary>
public class Workspace
{
    public const int SingletonId = 1;
    public const string DefaultName = "Marketing Kanban";
    public const string DefaultTimeZone = "Europe/Brussels";

    public int Id { get; set; }
    public string Name { get; set; } = DefaultName;

    /// <summary>IANA id. Decides what "today" and "the due date" mean for reminders and recurring tickets.</summary>
    public string TimeZone { get; set; } = DefaultTimeZone;

    /// <summary>png, jpeg or webp, at most 2 MB, checked by its bytes. Kept in the database so it is backed up with it.</summary>
    public byte[]? Logo { get; set; }
    public string? LogoContentType { get; set; }

    /// <summary>Goes up with every logo change; part of the logo URL so browsers and mail clients never show a stale one.</summary>
    public int LogoVersion { get; set; }

    /// <summary>Whether people may connect AI assistants (#156). Off until a Workspace Admin turns it on.</summary>
    public bool McpEnabled { get; set; }
}
