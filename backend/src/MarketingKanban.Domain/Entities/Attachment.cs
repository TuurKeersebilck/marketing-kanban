namespace MarketingKanban.Domain.Entities;

/// <summary>
/// A file on a ticket (business-rules#Attachments). The bytes live in attachment storage under <see cref="Id"/>;
/// the original name is only metadata, so it never reaches a path. Inline images of the description are
/// attachments too, kept out of the ticket's file list and swept once no description of the board uses them.
/// </summary>
public class Attachment : IDeletable
{
    public const long MaxBytes = 25L * 1024 * 1024;
    public const int MaxFileNameLength = 255;

    /// <summary>Served inline (shown in the browser); every other type is a download (security#Attachments).</summary>
    public static readonly IReadOnlySet<string> InlineImageTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image/png", "image/jpeg", "image/gif", "image/webp" };

    public Guid Id { get; set; }
    public Guid BoardId { get; set; }

    /// <summary>
    /// The ticket it was uploaded to. Null for an inline image whose ticket was deleted while another description of the
    /// board still shows it (#217): then the daily sweep removes it once nothing does.
    /// </summary>
    public Guid? TicketId { get; set; }

    /// <summary>An image pasted or dropped into the description, not a file in the list.</summary>
    public bool IsInline { get; set; }

    public string FileName { get; set; } = "";

    /// <summary>As the browser sent it: metadata only. Serving never trusts it beyond the inline image list.</summary>
    public string ContentType { get; set; } = "";

    public long Size { get; set; }
    public Guid UploadedById { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }

    public Ticket? Ticket { get; set; }
    public User UploadedBy { get; set; } = null!;

    /// <summary>Where the description links an inline image (DescriptionSanitizer keeps only these).</summary>
    public static string UrlOf(Guid boardId, Guid attachmentId) => $"/api/boards/{boardId}/attachments/{attachmentId}";
}
