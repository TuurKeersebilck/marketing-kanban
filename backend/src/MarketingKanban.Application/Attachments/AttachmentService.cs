using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Attachments;

public sealed record AttachmentDto(
    Guid Id,
    Guid TicketId,
    string FileName,
    string ContentType,
    long Size,
    bool IsInline,
    UserRefDto UploadedBy,
    DateTimeOffset CreatedAt,
    /// <summary>The download address; for an inline image also what the description links.</summary>
    string Url);

/// <summary>An attachment's bytes with what the download needs to know about them.</summary>
public sealed record AttachmentContent(string FileName, string ContentType, long Size, Stream Content);

/// <summary>
/// Files on tickets (business-rules#Attachments). Everything is scoped by board: an attachment of another
/// board is 404 like a missing one. Bytes go to <see cref="IAttachmentStorage"/>, named by id.
/// </summary>
public sealed class AttachmentService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, IAttachmentStorage storage, TimeProvider time,
    TicketService tickets)
{
    /// <summary>The ticket's files, oldest first; inline images of the description aren't listed.</summary>
    public async Task<IReadOnlyList<AttachmentDto>> ListAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && t.BoardId == boardId, ct))
            throw TicketNotFound();
        return await Project(db.Attachments.AsNoTracking().Where(a => a.TicketId == ticketId && a.BoardId == boardId && !a.IsInline)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.FileName)).ToListAsync(ct);
    }

    /// <summary>
    /// Stores the file, then its row. <paramref name="inline"/>: an image for the description (png, jpeg, gif
    /// or webp only), not logged and not in the list. A ticket deleted meanwhile is 404 and leaves no file.
    /// </summary>
    public async Task<AttachmentDto> UploadAsync(Guid boardId, Guid ticketId, Stream content, long length, string? fileName,
        string? contentType, bool inline, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        if (length > Attachment.MaxBytes)
            throw new ValidationException("FILE_TOO_LARGE", "Files can be at most 25 MB.");
        if (length == 0)
            throw new ValidationException("FILE_EMPTY", "This file is empty.");
        contentType = string.IsNullOrWhiteSpace(contentType) || contentType.Length > 255 ? "application/octet-stream" : contentType.Trim();
        if (inline && !Attachment.InlineImageTypes.Contains(contentType))
            throw NotAnImage();

        var ticket = await db.Tickets.AsNoTracking().Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => new { t.IsArchived }).SingleOrDefaultAsync(ct) ?? throw TicketNotFound();
        if (ticket.IsArchived)
            throw Archived();

        var now = time.GetUtcNow();
        var attachment = new Attachment
        {
            Id = Guid.NewGuid(), BoardId = boardId, TicketId = ticketId, IsInline = inline, FileName = CleanName(fileName),
            ContentType = contentType, Size = length, UploadedById = currentUser.UserId!.Value, CreatedAt = now,
        };
        await storage.SaveAsync(attachment.Id, content, ct);
        try
        {
            attachment.ContentType = CheckedType(attachment.Id, contentType, inline);
            // Storing a big file takes a while: the ticket can be deleted by now. (The catch below removes the file.)
            if (!await db.Tickets.AnyAsync(t => t.Id == ticketId, CancellationToken.None))
                throw TicketNotFound();
            db.Attachments.Add(attachment);
            if (!inline)
                Log(ticketId, TicketActivityType.AttachmentAdded, null, attachment.FileName, now);
            // Not the request token: a client going away while this commits must not delete the file of a saved row.
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException)
        {
            storage.Delete(attachment.Id);
            // The ticket was deleted for good between our read and the insert (FK).
            if (!await db.Tickets.AnyAsync(t => t.Id == ticketId, CancellationToken.None))
                throw TicketNotFound();
            throw;
        }
        catch
        {
            storage.Delete(attachment.Id);
            throw;
        }
        // After the row is saved, never in the block above: its failure must not delete a file that has a row.
        // Not the request token either: a client going away now doesn't undo a finished upload.
        if (!inline)
        {
            await TouchAsync(ticketId, now, CancellationToken.None);
            await tickets.CardChangedAsync(boardId, ticketId, CancellationToken.None); // the file count
        }
        return await Project(db.Attachments.AsNoTracking().Where(a => a.Id == attachment.Id)).SingleAsync(ct);
    }

    /// <summary>For the download endpoint. A missing row or a missing file is 404.</summary>
    public async Task<AttachmentContent> OpenAsync(Guid boardId, Guid attachmentId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        var attachment = await Visible(boardId, attachmentId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        var content = storage.OpenRead(attachment.Id) ?? throw NotFound();
        return new AttachmentContent(attachment.FileName, attachment.ContentType, attachment.Size, content);
    }

    /// <summary>
    /// A file in the list can be put back for 30 days (#231), so its bytes stay until then. An image of the description
    /// goes for good: the row first, then the file, which the sweep removes if that fails.
    /// </summary>
    public async Task DeleteAsync(Guid boardId, Guid attachmentId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketEdit, boardId, ct);
        var attachment = await Visible(boardId, attachmentId)
            .Select(a => new { a.TicketId, a.FileName, a.IsInline, IsArchived = a.Ticket != null && a.Ticket.IsArchived }).SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (attachment.IsArchived)
            throw Archived();

        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Of two deletes at once the second finds nothing: 404, and no second activity row.
        var one = db.Attachments.Where(a => a.Id == attachmentId);
        if (await (attachment.IsInline ? one.ExecuteDeleteAsync(ct) : one.MarkDeletedAsync(now, ct)) == 0)
            throw NotFound();
        if (!attachment.IsInline && attachment.TicketId is { } ticketId)
        {
            db.Deletions.Record(DeletedKind.Attachment, boardId, attachmentId, attachment.FileName, currentUser.UserId!.Value, now, ticketId);
            Log(ticketId, TicketActivityType.AttachmentRemoved, attachment.FileName, null, now);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // The ticket (and so this file) was deleted for good meanwhile: the new rows lost their ticket (FK).
                if (!await db.Tickets.AnyAsync(t => t.Id == ticketId, CancellationToken.None))
                    throw NotFound();
                throw;
            }
            await TouchAsync(ticketId, now, ct);
        }
        await tx.CommitAsync(ct);
        if (attachment.IsInline)
            storage.Delete(attachmentId); // logs instead of failing: a file left behind is the sweep's
        if (!attachment.IsInline && attachment.TicketId is { } changed)
            await tickets.CardChangedAsync(boardId, changed, CancellationToken.None); // the file count
    }

    /// <summary>Puts a deleted file back in its ticket's list (#231). In the caller's transaction; the caller saves.</summary>
    internal async Task PutBackAsync(Guid attachmentId, CancellationToken ct)
    {
        var attachment = await db.Attachments.OnlyDeleted().SingleOrDefaultAsync(a => a.Id == attachmentId, ct) ?? throw NotFound();
        attachment.DeletedAt = null;
        var now = time.GetUtcNow();
        Log(attachment.TicketId!.Value, TicketActivityType.AttachmentRestored, null, attachment.FileName, now);
        await TouchAsync(attachment.TicketId.Value, now, ct);
    }

    /// <summary>One file by its id: not a deleted one, and not on a deleted ticket. Without a ticket: see <see cref="InlineImages"/>.</summary>
    private IQueryable<Attachment> Visible(Guid boardId, Guid attachmentId) =>
        db.Attachments.AsNoTracking().Where(a => a.Id == attachmentId && a.BoardId == boardId
            && (a.TicketId == null || db.Tickets.Any(t => t.Id == a.TicketId)));

    private Task TouchAsync(Guid ticketId, DateTimeOffset now, CancellationToken ct) =>
        db.Tickets.Where(t => t.Id == ticketId).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);

    private void Log(Guid ticketId, TicketActivityType type, string? oldValue, string? newValue, DateTimeOffset now) =>
        db.TicketActivity.Add(new TicketActivity
        {
            Id = Guid.NewGuid(), TicketId = ticketId, ActorId = currentUser.UserId!.Value, Type = type,
            OldValue = oldValue, NewValue = newValue, CreatedAt = now,
        });

    private static IQueryable<AttachmentDto> Project(IQueryable<Attachment> attachments) =>
        attachments.Select(a => new AttachmentDto(a.Id, a.TicketId!.Value, a.FileName, a.ContentType, a.Size, a.IsInline,
            new UserRefDto(a.UploadedById, a.UploadedBy.DisplayName, User.AvatarUrlOf(a.UploadedById, a.UploadedBy.HasAvatar, a.UploadedBy.AvatarVersion)), a.CreatedAt, Attachment.UrlOf(a.BoardId, a.Id)));

    /// <summary>
    /// The name only (a browser may send a path), without control characters, at most 255 characters with
    /// its extension kept. Never used for storage: only shown and offered as the download name.
    /// </summary>
    public static string CleanName(string? fileName)
    {
        var name = (fileName ?? "").Replace('\\', '/');
        name = name[(name.LastIndexOf('/') + 1)..];
        name = new string(name.Where(c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
            return "file";
        if (name.Length <= Attachment.MaxFileNameLength)
            return name;
        var extension = Path.GetExtension(name);
        if (extension.Length > 20)
            extension = "";
        return name[..(Attachment.MaxFileNameLength - extension.Length)] + extension;
    }

    private static NotFoundException NotFound() => new("ATTACHMENT_NOT_FOUND", "File not found.");

    /// <summary>
    /// Image types are served inline, so the browser's word for them isn't taken: the file's first bytes decide.
    /// Not an image after all: refused for the description, kept as a plain download otherwise.
    /// </summary>
    private string CheckedType(Guid id, string declared, bool inline)
    {
        if (!Attachment.InlineImageTypes.Contains(declared))
            return declared;
        Span<byte> head = stackalloc byte[12];
        int read;
        using (var stored = storage.OpenRead(id) ?? throw new InvalidOperationException("The file just stored is missing."))
            read = stored.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        return SniffImageType(head[..read])
            ?? (inline ? throw NotAnImage() : "application/octet-stream");
    }

    /// <summary>png, jpeg, gif or webp by magic bytes; null for anything else.</summary>
    public static string? SniffImageType(ReadOnlySpan<byte> b) =>
        Workspaces.WorkspaceService.SniffImageType(b)
        ?? (b.StartsWith("GIF87a"u8) || b.StartsWith("GIF89a"u8) ? "image/gif" : null);

    private static ValidationException NotAnImage() =>
        new("ATTACHMENT_NOT_IMAGE", "Only PNG, JPEG, GIF and WebP images can go in the description.");

    private static NotFoundException TicketNotFound() => new("TICKET_NOT_FOUND", "Ticket not found.");
    private static ConflictException Archived() =>
        new("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to edit it.");
}
