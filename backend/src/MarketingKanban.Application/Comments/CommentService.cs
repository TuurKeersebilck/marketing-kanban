using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Comments;

/// <summary>
/// One comment as the caller sees it. <paramref name="CanEdit"/> and <paramref name="CanDelete"/> say what
/// the caller may do with it, so the panel only offers what the server allows.
/// </summary>
public sealed record CommentDto(
    Guid Id,
    Guid TicketId,
    AssigneeDto Author,
    /// <summary>Sanitized HTML.</summary>
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt,
    bool CanEdit,
    bool CanDelete);

/// <summary>
/// Comments on tickets (business-rules#Comments). Scoped to the board in the URL after the permission
/// check: a ticket or comment of another board is 404. Not a ticket edit: no row version, and the
/// ticket's own row (and so its version and UpdatedAt) is left alone, so an open edit never goes stale
/// because someone commented.
/// </summary>
public sealed class CommentService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time, IDescriptionSanitizer sanitizer,
    TicketNotifier notifier, TicketService tickets)
{
    /// <summary>The ticket's comments, newest first. Archived tickets too: they keep their comments.</summary>
    public async Task<IReadOnlyList<CommentDto>> ListAsync(Guid boardId, Guid ticketId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        if (!await db.Tickets.AnyAsync(t => t.Id == ticketId && t.BoardId == boardId, ct))
            throw TicketNotFound();
        var rights = await RightsAsync(boardId, ct);
        return await Project(db.Comments.AsNoTracking().Where(c => c.TicketId == ticketId)
                .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id), rights)
            .ToListAsync(ct);
    }

    /// <summary>Adds a comment and its CommentAdded activity in one save. Archived tickets are read-only.</summary>
    public async Task<CommentDto> AddAsync(Guid boardId, Guid ticketId, string body, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketComment, boardId, ct);
        body = await WithMentionsAsync(ValidBody(body), boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // the ticket can't be deleted before this is saved
        var archived = await db.Tickets.Where(t => t.Id == ticketId && t.BoardId == boardId)
            .Select(t => (bool?)t.IsArchived).SingleOrDefaultAsync(ct) ?? throw TicketNotFound();
        if (archived)
            throw Archived();

        var now = time.GetUtcNow();
        var comment = new Comment
        {
            Id = Guid.NewGuid(), TicketId = ticketId, AuthorId = currentUser.UserId!.Value, CreatedAt = now,
        };
        comment.SetBody(body, sanitizer);
        db.Comments.Add(comment);
        Log(boardId, ticketId, TicketActivityType.CommentAdded, null, now);
        // Someone mentioned gets "mentioned you" instead of "commented", watching or not (#94).
        var mentioned = await NotifyMentionsAsync(comment, ct);
        await notifier.QueueAsync(ticketId, NotificationEvent.Commented, TicketNotifier.CommentText(NotificationEvent.Commented, body), ct,
            already: mentioned, commentId: comment.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await tickets.CardChangedAsync(boardId, ticketId, CancellationToken.None); // the comment count
        return await ReadAsync(comment.Id, ct);
    }

    /// <summary>Only the author changes the text, and only while the ticket isn't archived. Not logged: the comment shows "edited".</summary>
    public async Task<CommentDto> EditAsync(Guid boardId, Guid commentId, string body, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketComment, boardId, ct);
        body = ValidBody(body);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // neither it nor its ticket can be deleted before this is saved
        var comment = await db.Comments.Include(c => c.Ticket)
            .SingleOrDefaultAsync(c => c.Id == commentId && c.Ticket.BoardId == boardId, ct) ?? throw NotFound();
        if (comment.AuthorId != currentUser.UserId)
            throw new ForbiddenException("COMMENT_NOT_YOURS", "Only its author can change a comment.");
        if (comment.Ticket.IsArchived)
            throw Archived();

        body = await WithMentionsAsync(body, boardId, ct, before: comment.Body);
        if (comment.Body != body)
        {
            var takenOut = sanitizer.MentionIds(comment.Body).Except(sanitizer.MentionIds(body)).Intersect(comment.NotifiedMentions).ToList();
            var untold = await notifier.NotToldYetAsync(commentId, takenOut, ct);
            comment.NotifiedMentions = comment.NotifiedMentions.Except(untold).ToList(); // put back later, they still hear of it
            comment.SetBody(body, sanitizer);
            comment.EditedAt = time.GetUtcNow();
            await NotifyMentionsAsync(comment, ct); // only people this comment hasn't notified yet
            await db.SaveChangesAsync(ct);
            if (takenOut.Count > 0)
                await notifier.WithdrawMentionsAsync(comment.TicketId, commentId, takenOut, ct);
            await notifier.UpdateCommentAsync(commentId, body, ct);
            await tx.CommitAsync(ct);
            await tickets.CardChangedAsync(boardId, comment.TicketId, CancellationToken.None); // a board that is being searched asks again (#259)
        }
        return await ReadAsync(commentId, ct);
    }

    /// <summary>
    /// The author, or someone who may delete any comment (Board Admins). Logged with the author's name. It can be put back
    /// for 30 days (#231); its notifications go for good, also from mail that still has to go out.
    /// </summary>
    public async Task DeleteAsync(Guid boardId, Guid commentId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.TicketComment, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // of two deletes at once the second finds nothing: 404, and no second activity row
        var comment = await db.Comments.AsNoTracking().Where(c => c.Id == commentId && c.Ticket.BoardId == boardId)
            .Select(c => new { c.TicketId, c.AuthorId, c.Body, AuthorName = c.Author.DisplayName, c.Ticket.IsArchived })
            .SingleOrDefaultAsync(ct) ?? throw NotFound();
        if (comment.AuthorId != currentUser.UserId && !await access.HasAsync(Permission.CommentDeleteAny, boardId, ct))
            throw new ForbiddenException("COMMENT_NOT_YOURS", "Only its author or a Board Admin can delete a comment.");
        if (comment.IsArchived)
            throw Archived();

        var now = time.GetUtcNow();
        await db.Comments.Where(c => c.Id == commentId).MarkDeletedAsync(now, ct);
        await notifier.WithdrawAsync(comment.TicketId, commentId, ct);
        var line = Log(boardId, comment.TicketId, TicketActivityType.CommentDeleted, comment.AuthorName, now, comment.AuthorId);
        db.Deletions.Record(DeletedKind.Comment, boardId, commentId, TicketNotifier.Excerpt(comment.Body), currentUser.UserId!.Value, now,
            line.Id, comment.TicketId, comment.AuthorId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await tickets.CardChangedAsync(boardId, comment.TicketId, CancellationToken.None); // the comment count
    }

    /// <summary>Puts a deleted comment back in its place (#231). Nobody is notified again. In the caller's transaction; the caller saves.</summary>
    internal async Task PutBackAsync(Guid boardId, Guid commentId, CancellationToken ct)
    {
        var comment = await db.Comments.OnlyDeleted().Include(c => c.Author).SingleOrDefaultAsync(c => c.Id == commentId, ct) ?? throw NotFound();
        comment.DeletedAt = null;
        db.TicketActivity.Add(new TicketActivity
        {
            Id = Guid.NewGuid(), TicketId = comment.TicketId, BoardId = boardId, ActorId = currentUser.UserId!.Value, Type = TicketActivityType.CommentRestored,
            NewValue = comment.Author.DisplayName, NewPersonId = comment.AuthorId, CreatedAt = time.GetUtcNow(),
        });
    }

    /// <summary>
    /// Mentions (#94) of people who can be on this board (enabled members and Workspace Admins, like
    /// assignees) are written with their current name; any other mention becomes plain text. In an edit, someone the
    /// comment mentioned already stays a mention after they left: as plain text, erasing them wouldn't find the name (#240).
    /// </summary>
    private async Task<string> WithMentionsAsync(string body, Guid boardId, CancellationToken ct, string? before = null)
    {
        var ids = sanitizer.MentionIds(body);
        if (ids.Count == 0)
            return body;
        var already = before is null ? [] : sanitizer.MentionIds(before);
        var assignable = Assignees.Assignable(db, boardId).Select(u => u.Id);
        var names = await db.Users.Where(u => ids.Contains(u.Id) && (already.Contains(u.Id) || assignable.Contains(u.Id)))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var resolved = sanitizer.ResolveMentions(body, names);
        if (resolved.Length > Comment.MaxBodyLength) // a long name can grow it
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["body"] = ["This comment is too long."] });
        return resolved;
    }

    /// <summary>
    /// "mentioned you" for everyone mentioned whom this comment hasn't notified yet. Returns who got it, per
    /// channel: there they don't also get "commented". Someone who switched mention emails off still gets the
    /// "commented" email as a watcher, but only the mention under the bell.
    /// </summary>
    private async Task<TicketNotifier.Delivered> NotifyMentionsAsync(Comment comment, CancellationToken ct)
    {
        var fresh = sanitizer.MentionIds(comment.Body).Except(comment.NotifiedMentions).ToList();
        if (fresh.Count == 0)
            return TicketNotifier.Delivered.None;
        var queued = await notifier.QueueToAsync(comment.TicketId, NotificationEvent.Mentioned,
            TicketNotifier.CommentText(NotificationEvent.Mentioned, comment.Body), fresh, ct, comment.Id);
        // Everyone mentioned counts as notified, also those who switched it off: turning it on later
        // doesn't send old mentions. A new list, so EF sees the change.
        comment.NotifiedMentions = [.. comment.NotifiedMentions, .. fresh];
        return queued;
    }

    private sealed record Rights(Guid UserId, bool DeleteAny, bool Comment);

    /// <summary>Asked once per request: the same answer holds for every comment of the board.</summary>
    private async Task<Rights> RightsAsync(Guid boardId, CancellationToken ct) => new(
        currentUser.UserId!.Value,
        await access.HasAsync(Permission.CommentDeleteAny, boardId, ct),
        await access.HasAsync(Permission.TicketComment, boardId, ct));

    private static IQueryable<CommentDto> Project(IQueryable<Comment> comments, Rights rights) =>
        comments.Select(c => new CommentDto(
            c.Id, c.TicketId, new AssigneeDto(c.AuthorId, c.Author.DisplayName, c.Author.IsDisabled && c.Author.ErasedAt == null, User.AvatarUrlOf(c.AuthorId, c.Author.HasAvatar, c.Author.AvatarVersion)), c.Body,
            c.CreatedAt, c.EditedAt,
            rights.Comment && !c.Ticket.IsArchived && c.AuthorId == rights.UserId,
            rights.Comment && !c.Ticket.IsArchived && (c.AuthorId == rights.UserId || rights.DeleteAny)));

    private async Task<CommentDto> ReadAsync(Guid commentId, CancellationToken ct)
    {
        // Nothing: it or its ticket was deleted right after the change.
        var boardId = await db.Comments.Where(c => c.Id == commentId).Select(c => (Guid?)c.Ticket.BoardId).SingleOrDefaultAsync(ct) ?? throw NotFound();
        return await Project(db.Comments.AsNoTracking().Where(c => c.Id == commentId), await RightsAsync(boardId, ct))
            .SingleOrDefaultAsync(ct) ?? throw NotFound();
    }

    private TicketActivity Log(Guid boardId, Guid ticketId, TicketActivityType type, string? oldValue, DateTimeOffset now, Guid? oldPersonId = null)
    {
        var row = new TicketActivity
        {
            Id = Guid.NewGuid(), TicketId = ticketId, BoardId = boardId, ActorId = currentUser.UserId!.Value, Type = type,
            OldValue = oldValue, OldPersonId = oldPersonId, CreatedAt = now,
        };
        db.TicketActivity.Add(row);
        return row;
    }

    private string ValidBody(string body)
    {
        var clean = sanitizer.SanitizeComment(body);
        if (clean is null || clean.Length > Comment.MaxBodyLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]>
                {
                    ["body"] = [clean is null ? "Write something first." : "This comment is too long."],
                });
        return clean;
    }

    private static NotFoundException NotFound() => new("COMMENT_NOT_FOUND", "Comment not found.");
    private static NotFoundException TicketNotFound() => new("TICKET_NOT_FOUND", "Ticket not found.");
    private static ConflictException Archived() =>
        new("TICKET_ARCHIVED", "Archived tickets are read-only. Restore it to comment.");
}
