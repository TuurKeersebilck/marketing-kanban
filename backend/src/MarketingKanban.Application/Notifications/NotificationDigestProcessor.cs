using System.Globalization;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Email;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MarketingKanban.Application.Notifications;

/// <summary>
/// Turns pending notifications into emails (business-rules#Notifications): a recipient's changes to one
/// ticket go out together in one email, <see cref="Window"/> after the first of them, through the outbox.
/// Changes that come in after a group was sent start a new group. One instance is assumed, like the outbox.
/// </summary>
public sealed class NotificationDigestProcessor(
    IAppDbContext db, EmailOutbox outbox, Branding branding, AppLinks links, TimeProvider time,
    ILogger<NotificationDigestProcessor> logger)
{
    /// <summary>How long the first change of a group waits for more.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);

    private const int BatchSize = 50;

    /// <summary>Workspace roles that see every board (Workspace Admin), from RolePermissions, not by name.</summary>
    private static readonly WorkspaceRole[] SeeEveryBoard = Enum.GetValues<WorkspaceRole>()
        .Where(r => RolePermissions.Grants(r, null, Permission.BoardView)).ToArray();

    /// <summary>Sends every group whose first change is at least <see cref="Window"/> old. Returns how many emails it queued.</summary>
    public async Task<int> ProcessDueAsync(CancellationToken ct)
    {
        var cutoff = time.GetUtcNow() - Window;
        var groups = await db.PendingNotifications
            .GroupBy(n => new { n.RecipientId, n.TicketId })
            .Where(g => g.Min(n => n.CreatedAt) <= cutoff)
            .OrderBy(g => g.Min(n => n.CreatedAt))
            .Select(g => g.Key)
            .Take(BatchSize)
            .ToListAsync(ct);
        var queued = 0;
        foreach (var group in groups)
        {
            try
            {
                if (await SendAsync(group.RecipientId, group.TicketId, ct))
                    queued++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // One bad group mustn't hold up the others; it is tried again on the next pass.
                logger.LogError(ex, "Notification digest for ticket {TicketId} failed", group.TicketId);
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
        return queued;
    }

    /// <summary>One recipient's changes to one ticket: queued as one email (if they may still get it), then deleted, in one save.</summary>
    private async Task<bool> SendAsync(Guid recipientId, Guid ticketId, CancellationToken ct)
    {
        var rows = await db.PendingNotifications.Where(n => n.RecipientId == recipientId && n.TicketId == ticketId)
            .OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).ToListAsync(ct);
        if (rows.Count == 0)
            return false;
        var actors = await db.Users.Where(u => rows.Select(r => r.ActorId).Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var ticket = await db.Tickets.Where(t => t.Id == ticketId)
            .Select(t => new { t.BoardId, t.Board.Prefix, t.Number, t.Title }).SingleAsync(ct);
        var recipient = await db.Users.Where(u => u.Id == recipientId)
            .Select(u => new
            {
                u.Email, u.IsDisabled,
                // Still able to see the board: removed members get nothing about it any more.
                CanSee = SeeEveryBoard.Contains(u.WorkspaceRole) || db.BoardMembers.Any(m => m.BoardId == ticket.BoardId && m.UserId == u.Id),
            })
            .SingleAsync(ct);

        var sent = false;
        if (!recipient.IsDisabled && recipient.CanSee && recipient.Email is { Length: > 0 } email)
        {
            var key = Ticket.FormatKey(ticket.Prefix, ticket.Number);
            var zone = await TimeZoneAsync(ct);
            var lines = rows.Select(r =>
                $"{actors.GetValueOrDefault(r.ActorId, "Someone")} {r.Text} ({TimeZoneInfo.ConvertTime(r.CreatedAt, zone).ToString("HH:mm", CultureInfo.InvariantCulture)})");
            var content = EmailTemplate.Render(await branding.GetAsync(ct), $"{key} {ticket.Title}",
                [rows.Count == 1 ? $"An update to {key} {ticket.Title}:" : $"{rows.Count} updates to {key} {ticket.Title}:", .. lines],
                new EmailAction($"Open {key}", links.Absolute($"/b/{ticket.Prefix}/{key}")),
                $"You get this because you watch {key}. Choose which emails you get in Settings, Notifications.");
            // Named by the group's first row: a retry of this pass (the delete below failed) can't send it twice.
            sent = await outbox.EnqueueAsync($"notify:{recipientId}:{rows[0].Id}", email, content, ct);
        }
        db.PendingNotifications.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return sent;
    }

    private TimeZoneInfo? _zone;

    private async Task<TimeZoneInfo> TimeZoneAsync(CancellationToken ct)
    {
        if (_zone is not null)
            return _zone;
        var id = await db.Workspaces.Where(w => w.Id == Workspace.SingletonId).Select(w => w.TimeZone).SingleAsync(ct);
        return _zone = TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }
}
