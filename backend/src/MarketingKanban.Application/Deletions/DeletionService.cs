using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Activity;
using MarketingKanban.Application.Attachments;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Boards;
using MarketingKanban.Application.Comments;
using MarketingKanban.Application.Labels;
using MarketingKanban.Application.Recurring;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Deletions;

/// <param name="Author">Of a comment.</param>
/// <param name="TicketKey">The ticket itself, or the one a comment or file was on.</param>
/// <param name="TicketDeleted">For a comment or file: its ticket is deleted too, and has to be restored first.</param>
/// <param name="GoneAt">When the cleanup deletes it for good.</param>
public sealed record DeletionDto(
    Guid Id, DeletedKind Kind, string Name, UserRefDto? Author, string? TicketKey, bool TicketDeleted,
    UserRefDto DeletedBy, DateTimeOffset DeletedAt, DateTimeOffset GoneAt);

/// <param name="Column">Where a ticket is now, or where a recurring ticket creates its tickets. Null: a ticket in the archive.</param>
public sealed record RestoredDto(DeletedKind Kind, string Name, string? TicketKey, string? Column);

/// <summary>
/// What was deleted on a board (business-rules#Deleted things, #231): Board Admins see it, put it back, or delete it for
/// good. The services of each kind mark it as deleted and know how to put it back; this one does it as a whole, in one
/// transaction under the board lock.
/// </summary>
public sealed class DeletionService(
    IAppDbContext db, IAccessService access, ICurrentUser currentUser, IAttachmentStorage storage, TimeProvider time,
    TicketService tickets, CommentService comments, AttachmentService attachments, LabelService labels, BoardFieldService fields,
    DescriptionTemplateService templates, RecurringTaskService recurring, BoardLog log, Realtime.IBoardEvents events, ILogger<DeletionService> logger)
{
    public const int PageSize = 50;

    /// <summary>
    /// Newest first, a page at a time: <paramref name="before"/> and <paramref name="beforeId"/> are of the last row shown.
    /// </summary>
    public async Task<IReadOnlyList<DeletionDto>> ListAsync(Guid boardId, ActivityFilter filter, DateTimeOffset? before, Guid? beforeId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        if (before.HasValue != beforeId.HasValue)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["before"] = ["Give both before and beforeId, or neither."] });

        var deletions = db.Deletions.Where(d => d.BoardId == boardId);
        if (filter.Automation)
            return []; // the app itself deletes nothing that can be restored
        if (filter.PersonId is { } person)
            deletions = deletions.Where(d => d.DeletedById == person);
        if (filter.Ticket is { } number)
            deletions = deletions.Where(d => d.Ticket!.Number == number);
        if (filter.Kind is { } kind)
        {
            var kinds = Enum.GetValues<DeletedKind>().Where(k => ActivityService.KindOf(BoardLog.SubjectOf(k)) == kind).ToList();
            deletions = deletions.Where(d => kinds.Contains(d.Kind));
        }
        if (before is { } at && beforeId is { } id)
        {
            at = at.ToUniversalTime(); // Npgsql only takes UTC
            deletions = deletions.Where(d => d.DeletedAt < at || (d.DeletedAt == at && d.Id.CompareTo(id) < 0));
        }
        return (await ReadAsync(deletions.OrderByDescending(d => d.DeletedAt).ThenByDescending(d => d.Id).Take(PageSize), ct)).Select(d => d.Deletion).ToList();
    }

    /// <summary>Of these lines in the Activity page, those whose deletion can still be undone. No permission check.</summary>
    internal async Task<Dictionary<Guid, DeletionDto>> OfActivityAsync(Guid boardId, IReadOnlyCollection<Guid> activityIds, CancellationToken ct) =>
        (await ReadAsync(db.Deletions.Where(d => d.BoardId == boardId && activityIds.Contains(d.ActivityId)), ct)).ToDictionary(d => d.ActivityId, d => d.Deletion);

    private static async Task<List<(Guid ActivityId, DeletionDto Deletion)>> ReadAsync(IQueryable<Deletion> deletions, CancellationToken ct)
    {
        var rows = await deletions.AsNoTracking()
            .WithDeleted() // the ticket's number, also when it is the ticket that was deleted
            .Select(d => new
            {
                d.Id, d.ActivityId, d.Kind, d.Name, d.DeletedAt, d.Board.Prefix, Number = (int?)d.Ticket!.Number,
                TicketDeleted = d.Kind != DeletedKind.Ticket && d.Ticket!.DeletedAt != null,
                Author = d.Author == null ? null : new UserRefDto(d.Author.Id, d.Author.DisplayName, User.AvatarUrlOf(d.Author.Id, d.Author.HasAvatar, d.Author.AvatarVersion)),
                DeletedBy = new UserRefDto(d.DeletedById, d.DeletedBy.DisplayName, User.AvatarUrlOf(d.DeletedById, d.DeletedBy.HasAvatar, d.DeletedBy.AvatarVersion)),
            })
            .ToListAsync(ct);
        return rows.Select(d => (d.ActivityId, new DeletionDto(d.Id, d.Kind, d.Name, d.Author,
            d.Number is { } number ? Ticket.FormatKey(d.Prefix, number) : null, d.TicketDeleted, d.DeletedBy, d.DeletedAt, d.DeletedAt + Deletion.KeepFor))).ToList();
    }

    /// <summary>
    /// Puts it back as it was. <paramref name="name"/>: another name for a label, field or template whose own is in use by
    /// now (409 with the code of creating one: LABEL_NAME_TAKEN, FIELD_NAME_TAKEN, TEMPLATE_NAME_TAKEN).
    /// </summary>
    public async Task<RestoredDto> RestoreAsync(Guid boardId, Guid id, string? name, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct); // of two at once, the second finds nothing
        var deletion = await db.Deletions.SingleOrDefaultAsync(d => d.Id == id && d.BoardId == boardId, ct) ?? throw NotFound();
        if (deletion.Kind is DeletedKind.Comment or DeletedKind.Attachment && !await db.Tickets.AnyAsync(t => t.Id == deletion.TicketId, ct))
            throw new ConflictException("TICKET_DELETED", "The ticket it was on is deleted too. Restore that first.");

        var restored = new RestoredDto(deletion.Kind, deletion.Name, null, null);
        switch (deletion.Kind)
        {
            case DeletedKind.Ticket:
                var (key, column) = await tickets.PutBackAsync(boardId, deletion.ItemId, ct);
                restored = restored with { TicketKey = key, Column = column };
                break;
            case DeletedKind.Comment:
                await comments.PutBackAsync(boardId, deletion.ItemId, ct);
                break;
            case DeletedKind.Attachment:
                await attachments.PutBackAsync(deletion.ItemId, ct);
                break;
            case DeletedKind.Label:
                restored = restored with { Name = await labels.PutBackAsync(boardId, deletion.ItemId, name, ct) };
                break;
            case DeletedKind.Field:
                restored = restored with { Name = await fields.PutBackAsync(boardId, deletion.ItemId, name, ct) };
                break;
            case DeletedKind.Template:
                restored = restored with { Name = await templates.PutBackAsync(boardId, deletion.ItemId, name, ct) };
                break;
            case DeletedKind.RecurringTicket:
                restored = restored with { Column = await recurring.PutBackAsync(boardId, deletion.ItemId, ct) };
                break;
            default:
                throw new InvalidOperationException($"Restoring a {deletion.Kind} isn't written.");
        }
        db.Deletions.Remove(deletion);
        if (deletion.Kind is not (DeletedKind.Ticket or DeletedKind.Comment or DeletedKind.Attachment)) // those say so in the ticket's history
            log.Add(boardId, BoardLog.SubjectOf(deletion.Kind), BoardAction.Restored, restored.Name, restored.Name == deletion.Name ? null : deletion.Name);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        if (deletion.Kind is DeletedKind.Comment or DeletedKind.Attachment)
            await tickets.CardChangedAsync(boardId, deletion.TicketId!.Value, CancellationToken.None); // its counts
        else
            await events.BoardChangedAsync(boardId, CancellationToken.None);
        return restored;
    }

    /// <summary>Deletes it for good now, without waiting for the cleanup. Something someone just restored is 404, and stays.</summary>
    public async Task RemoveAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var kind = await RemoveForGoodAsync(boardId, id, ct) ?? throw NotFound();
        logger.LogInformation("{Kind} of deletion {DeletionId} on board {BoardId} deleted for good by user {UserId}", kind, id, boardId, currentUser.UserId);
        await events.BoardChangedAsync(boardId, CancellationToken.None); // other admins with the list open
    }

    /// <summary>Deletes for good what was deleted longer than <see cref="Deletion.KeepFor"/> ago. Returns how many. One that fails is tried again next time.</summary>
    public async Task<int> CleanupAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - Deletion.KeepFor;
        var old = await db.Deletions.Where(d => d.DeletedAt < cutoff).OrderBy(d => d.DeletedAt).Select(d => new { d.Id, d.BoardId }).ToListAsync(ct);
        var removed = 0;
        var changedBoards = new HashSet<Guid>();
        foreach (var deletion in old)
        {
            try
            {
                if (await RemoveForGoodAsync(deletion.BoardId, deletion.Id, ct) is null)
                    continue;
                removed++;
                changedBoards.Add(deletion.BoardId);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "Deleting for good failed for deletion {DeletionId} on board {BoardId}", deletion.Id, deletion.BoardId);
            }
            finally
            {
                db.ChangeTracker.Clear(); // what a failed one wanted to log mustn't go along with the next
            }
        }
        foreach (var boardId in changedBoards) // an admin with the Activity page open
            await events.BoardChangedAsync(boardId, CancellationToken.None);
        return removed;
    }

    /// <summary>Null when it isn't there (anymore). The files after the commit; one that can't be removed is the daily sweep's.</summary>
    private async Task<DeletedKind?> RemoveForGoodAsync(Guid boardId, Guid id, CancellationToken ct)
    {
        IReadOnlyList<Guid> files = [];
        DeletedKind kind;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            await db.LockBoardAsync(boardId, ct);
            var one = db.Deletions.Where(d => d.Id == id && d.BoardId == boardId);
            if (await one.WithDeleted().Select(d => new { d.Kind, d.ItemId, d.Name, Ticket = (int?)d.Ticket!.Number, d.DeletedById, By = d.DeletedBy.DisplayName })
                    .SingleOrDefaultAsync(ct) is not { } deletion)
                return null;
            // Not what a ticket, comment or file was called: deleting for good is also for what nobody may see anymore.
            log.Add(boardId, BoardLog.SubjectOf(deletion.Kind), BoardAction.DeletedForGood, deletion.Ticket is null ? deletion.Name : "",
                deletion.DeletedById == currentUser.UserId ? null : deletion.By, ticketNumber: deletion.Ticket,
                oldPeople: deletion.DeletedById == currentUser.UserId ? null : [deletion.DeletedById]);
            var itemId = deletion.ItemId;
            switch (kind = deletion.Kind)
            {
                case DeletedKind.Ticket:
                    files = await tickets.RemoveForGoodAsync(itemId, ct);
                    break;
                case DeletedKind.Attachment:
                    files = [itemId];
                    await db.Attachments.OnlyDeleted().Where(a => a.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                case DeletedKind.Comment:
                    await db.Comments.OnlyDeleted().Where(c => c.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                case DeletedKind.Label:
                    await db.Labels.OnlyDeleted().Where(l => l.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                case DeletedKind.Field:
                    await db.CustomFields.OnlyDeleted().Where(f => f.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                case DeletedKind.Template:
                    await db.DescriptionTemplates.OnlyDeleted().Where(t => t.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                case DeletedKind.RecurringTicket:
                    await db.RecurringTasks.OnlyDeleted().Where(r => r.Id == itemId).ExecuteDeleteAsync(ct);
                    break;
                default:
                    throw new InvalidOperationException($"Deleting a {kind} for good isn't written.");
            }
            await one.ExecuteDeleteAsync(ct); // a ticket's went with it
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        foreach (var file in files)
            storage.Delete(file);
        return kind;
    }

    private static NotFoundException NotFound() =>
        new("DELETION_NOT_FOUND", "This isn't in the list anymore: someone restored it, or it was deleted for good.");
}
