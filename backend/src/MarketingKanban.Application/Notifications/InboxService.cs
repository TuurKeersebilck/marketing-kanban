using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Realtime;
using MarketingKanban.Application.Tickets;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Notifications;

public sealed record InboxItemDto(
    Guid Id, string Event, string Text, UserRefDto? Actor,
    Guid BoardId, string BoardPrefix, Guid TicketId, string TicketKey, string TicketTitle,
    DateTimeOffset CreatedAt, bool Read);

/// <summary><paramref name="Unread"/> counts every unread one, also past the list.</summary>
public sealed record InboxDto(int Unread, IReadOnlyList<InboxItemDto> Items);

/// <summary>
/// The caller's own notifications under the bell (business-rules#In-app notifications, #95). Only ones about
/// boards they can see now: someone removed from a board no longer sees what it said.
/// </summary>
public sealed class InboxService(IAppDbContext db, ICurrentUser currentUser, IAccessService access, TimeProvider time,
    InboxSignals signals)
{
    public const int ListSize = 50;

    public async Task<InboxDto> GetAsync(CancellationToken ct)
    {
        var mine = await MineAsync(ct);
        var unread = await mine.CountAsync(i => i.ReadAt == null, ct);
        var items = await mine.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id).Take(ListSize)
            .Select(i => new
            {
                i.Id, i.Event, i.Text, i.ActorId, ActorName = i.Actor == null ? null : i.Actor.DisplayName,
                i.Ticket.BoardId, i.Ticket.Board.Prefix, i.TicketId, i.Ticket.Number, i.Ticket.Title, i.CreatedAt, i.ReadAt,
            })
            .ToListAsync(ct);
        return new InboxDto(unread, items.Select(i => new InboxItemDto(
            i.Id, i.Event.ToString(), i.Text, i.ActorId is { } a ? new UserRefDto(a, i.ActorName!, null) : null,
            i.BoardId, i.Prefix, i.TicketId, Ticket.FormatKey(i.Prefix, i.Number), i.Title, i.CreatedAt, i.ReadAt != null)).ToList());
    }

    /// <summary>Opening one reads every unread notification about the same ticket: the ticket is what was looked at.</summary>
    public async Task MarkReadAsync(Guid id, CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var ticketId = await (await MineAsync(ct)).Where(i => i.Id == id).Select(i => (Guid?)i.TicketId).SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("NOTIFICATION_NOT_FOUND", "Notification not found.");
        var now = time.GetUtcNow();
        await db.InboxItems.Where(i => i.RecipientId == me && i.TicketId == ticketId && i.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ReadAt, now), ct);
        signals.Add([me]); // the count in the caller's other tabs
    }

    public async Task MarkAllReadAsync(CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var now = time.GetUtcNow();
        await db.InboxItems.Where(i => i.RecipientId == me && i.ReadAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.ReadAt, now), ct);
        signals.Add([me]);
    }

    /// <summary>Removes notifications older than <see cref="InboxItem.RetentionDays"/> days, read or not. Returns how many.</summary>
    public Task<int> CleanupAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow().AddDays(-InboxItem.RetentionDays);
        return db.InboxItems.Where(i => i.CreatedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    private async Task<IQueryable<InboxItem>> MineAsync(CancellationToken ct)
    {
        var me = currentUser.UserId!.Value;
        var visible = await access.VisibleBoardsAsync(ct);
        return db.InboxItems.AsNoTracking().Where(i => i.RecipientId == me && visible.Any(b => b.Id == i.Ticket.BoardId));
    }
}
