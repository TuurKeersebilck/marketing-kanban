using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Labels;

public sealed record LabelDto(Guid Id, string Name, LabelColor Color);

/// <summary>
/// Board settings → Labels (business-rules#Labels). Every change runs under the board lock, like ticket
/// labelling, so a name check can't race another create and a delete can't race someone adding it.
/// </summary>
public sealed class LabelService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time,
    Activity.BoardLog log, Realtime.IBoardEvents events)
{
    /// <summary>For everyone on the board (pickers, filters), by name.</summary>
    public async Task<IReadOnlyList<LabelDto>> ListAsync(Guid boardId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardView, boardId, ct);
        return await db.Labels.AsNoTracking().Where(l => l.BoardId == boardId).OrderBy(l => l.NormalizedName)
            .Select(l => new LabelDto(l.Id, l.Name, l.Color)).ToListAsync(ct);
    }

    /// <summary>Board settings, and the ticket's label picker for everyone on the board (#92).</summary>
    public async Task<LabelDto> CreateAsync(Guid boardId, string name, LabelColor color, CancellationToken ct)
    {
        await access.RequireAsync(Permission.LabelCreate, boardId, ct);
        var valid = ValidName(name);
        EnsureDefined(color);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        await EnsureFreeAsync(boardId, valid, null, ct);
        await EnsureRoomAsync(boardId, ct);
        var label = new Label
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = valid, NormalizedName = Label.Normalize(valid), Color = color,
            CreatedAt = time.GetUtcNow(),
        };
        db.Labels.Add(label);
        log.Add(boardId, BoardSubject.Label, BoardAction.Added, valid, newValue: color.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return new LabelDto(label.Id, label.Name, label.Color);
    }

    /// <summary>Rename or recolour. Tickets show the new name at once; their activity keeps the old one.</summary>
    public async Task<LabelDto> UpdateAsync(Guid boardId, Guid labelId, string name, LabelColor color, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        var valid = ValidName(name);
        EnsureDefined(color);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var label = await db.Labels.SingleOrDefaultAsync(l => l.Id == labelId && l.BoardId == boardId, ct) ?? throw NotFound();
        await EnsureFreeAsync(boardId, valid, labelId, ct);
        log.Renamed(boardId, BoardSubject.Label, label.Name, valid);
        log.Changed(boardId, BoardSubject.Label, valid, BoardDetail.Color, label.Color.ToString(), color.ToString());
        label.Name = valid;
        label.NormalizedName = Label.Normalize(valid);
        label.Color = color;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return new LabelDto(label.Id, label.Name, label.Color);
    }

    /// <summary>
    /// Leaves every ticket (each gets a LabelRemoved row). A Board Admin can put it back for 30 days (#231): which tickets
    /// had it stays stored, but nothing shows it.
    /// </summary>
    public async Task DeleteAsync(Guid boardId, Guid labelId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockBoardAsync(boardId, ct);
        var name = await db.Labels.Where(l => l.Id == labelId && l.BoardId == boardId).Select(l => l.Name)
            .SingleOrDefaultAsync(ct) ?? throw NotFound();
        var now = time.GetUtcNow();
        await LogOnTicketsAsync(boardId, labelId, TicketActivityType.LabelRemoved, name, null, now, ct);
        log.Deleted(DeletedKind.Label, boardId, labelId, name, now);
        await db.SaveChangesAsync(ct);
        await db.Labels.Where(l => l.Id == labelId).MarkDeletedAsync(now, ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
    }

    /// <summary>
    /// Puts a deleted label back on the tickets that had it (#231). <paramref name="name"/> when its own is in use by now.
    /// In the caller's transaction, which holds the board lock; the caller saves.
    /// </summary>
    internal async Task<string> PutBackAsync(Guid boardId, Guid labelId, string? name, CancellationToken ct)
    {
        var label = await db.Labels.OnlyDeleted().SingleOrDefaultAsync(l => l.Id == labelId && l.BoardId == boardId, ct) ?? throw NotFound();
        label.Name = name is null ? label.Name : ValidName(name);
        label.NormalizedName = Label.Normalize(label.Name);
        await EnsureFreeAsync(boardId, label.Name, labelId, ct);
        await EnsureRoomAsync(boardId, ct);
        label.DeletedAt = null;
        await LogOnTicketsAsync(boardId, labelId, TicketActivityType.LabelAdded, null, label.Name, time.GetUtcNow(), ct);
        return label.Name;
    }

    /// <summary>On every ticket with this label. Deleted ones too: they can come back, and then their history is right.</summary>
    private async Task LogOnTicketsAsync(Guid boardId, Guid labelId, TicketActivityType type, string? oldValue, string? newValue, DateTimeOffset now, CancellationToken ct)
    {
        var ticketIds = await db.TicketLabels.WithDeleted().Where(tl => tl.LabelId == labelId).Select(tl => tl.TicketId).ToListAsync(ct);
        await db.Tickets.Where(t => ticketIds.Contains(t.Id)).ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        foreach (var ticketId in ticketIds)
            db.TicketActivity.Add(new TicketActivity
            {
                Id = Guid.NewGuid(), TicketId = ticketId, BoardId = boardId, FromBoardChange = true, ActorId = currentUser.UserId!.Value,
                Type = type, OldValue = oldValue, NewValue = newValue, CreatedAt = now,
            });
    }

    /// <summary>Under the board lock, so parallel creates can't pass the limit together.</summary>
    private async Task EnsureRoomAsync(Guid boardId, CancellationToken ct)
    {
        if (await db.Labels.CountAsync(l => l.BoardId == boardId, ct) >= Label.MaxPerBoard)
            throw new ConflictException("LABEL_LIMIT",
                $"A board can have at most {Label.MaxPerBoard} labels. A Board Admin can delete unused ones in Board settings.");
    }

    private async Task EnsureFreeAsync(Guid boardId, string name, Guid? except, CancellationToken ct)
    {
        var normalized = Label.Normalize(name);
        if (await db.Labels.AnyAsync(l => l.BoardId == boardId && l.NormalizedName == normalized && l.Id != except, ct))
            throw new ConflictException("LABEL_NAME_TAKEN", "This board already has a label with that name.");
    }

    private static string ValidName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length is 0 or > Label.MaxNameLength)
            throw new ValidationException("VALIDATION_FAILED", $"A label name is 1 to {Label.MaxNameLength} characters.",
                new Dictionary<string, string[]> { ["name"] = [$"Enter 1 to {Label.MaxNameLength} characters."] });
        return trimmed;
    }

    private static void EnsureDefined(LabelColor color)
    {
        if (!Enum.IsDefined(color))
            throw new ValidationException("VALIDATION_FAILED", "Pick a colour from the palette.");
    }

    private static NotFoundException NotFound() => new("LABEL_NOT_FOUND", "Label not found.");
}
