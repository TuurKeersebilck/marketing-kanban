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
public sealed class LabelService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, TimeProvider time, Realtime.IBoardEvents events)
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
        await LockBoardAsync(boardId, ct);
        await EnsureFreeAsync(boardId, valid, null, ct);
        // Under the board lock, so parallel creates can't pass the limit together.
        if (await db.Labels.CountAsync(l => l.BoardId == boardId, ct) >= Label.MaxPerBoard)
            throw new ConflictException("LABEL_LIMIT",
                $"A board can have at most {Label.MaxPerBoard} labels. A Board Admin can delete unused ones in Board settings.");
        var label = new Label
        {
            Id = Guid.NewGuid(), BoardId = boardId, Name = valid, NormalizedName = Label.Normalize(valid), Color = color,
            CreatedAt = time.GetUtcNow(),
        };
        db.Labels.Add(label);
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
        await LockBoardAsync(boardId, ct);
        var label = await db.Labels.SingleOrDefaultAsync(l => l.Id == labelId && l.BoardId == boardId, ct) ?? throw NotFound();
        await EnsureFreeAsync(boardId, valid, labelId, ct);
        label.Name = valid;
        label.NormalizedName = Label.Normalize(valid);
        label.Color = color;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
        return new LabelDto(label.Id, label.Name, label.Color);
    }

    /// <summary>Removes it from every ticket (each gets a LabelRemoved row), then the label itself.</summary>
    public async Task DeleteAsync(Guid boardId, Guid labelId, CancellationToken ct)
    {
        await access.RequireAsync(Permission.BoardManage, boardId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockBoardAsync(boardId, ct);
        var name = await db.Labels.Where(l => l.Id == labelId && l.BoardId == boardId).Select(l => l.Name)
            .SingleOrDefaultAsync(ct) ?? throw NotFound();
        // Ticket deletes don't take the board lock. Updating the labelled tickets first locks their rows:
        // a delete already running finishes first (and its row drops out of the read below), a later one
        // waits for this transaction, so no activity row below can lose its ticket.
        var now = time.GetUtcNow();
        await db.Tickets.Where(t => t.Labels.Any(tl => tl.LabelId == labelId))
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.UpdatedAt, now), ct);
        var ticketIds = await db.TicketLabels.Where(tl => tl.LabelId == labelId).Select(tl => tl.TicketId).ToListAsync(ct);
        foreach (var ticketId in ticketIds)
            db.TicketActivity.Add(new TicketActivity
            {
                Id = Guid.NewGuid(), TicketId = ticketId, ActorId = currentUser.UserId!.Value,
                Type = TicketActivityType.LabelRemoved, OldValue = name, CreatedAt = now,
            });
        await db.SaveChangesAsync(ct);
        await db.Labels.Where(l => l.Id == labelId).ExecuteDeleteAsync(ct); // the TicketLabels rows go by cascade
        await tx.CommitAsync(ct);
        await events.BoardChangedAsync(boardId, ct);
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

    /// <summary>Same lock as TicketService and ColumnService: a no-op update of the board row.</summary>
    private Task LockBoardAsync(Guid boardId, CancellationToken ct) =>
        db.Boards.Where(b => b.Id == boardId).ExecuteUpdateAsync(s => s.SetProperty(b => b.Name, b => b.Name), ct);
}
