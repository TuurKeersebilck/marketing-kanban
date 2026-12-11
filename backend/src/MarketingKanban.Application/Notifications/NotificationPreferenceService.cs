using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Notifications;

public sealed record NotificationDefaultDto(NotificationEvent Event, bool Enabled);

/// <summary>A user's choice (null: use the default) next to the default it falls back to.</summary>
public sealed record NotificationPreferenceDto(NotificationEvent Event, bool? Enabled, bool Default);

/// <summary>
/// Which notifications people get (business-rules#Notifications): the Workspace Admin sets a default per
/// event, each user may override it. Resolution: the user's choice, else the workspace default, else the built-in default (NotificationDefault.BuiltIn: on, except reminders for watched tickets).
/// </summary>
public sealed class NotificationPreferenceService(IAppDbContext db, IAccessService access, ICurrentUser currentUser)
{
    private static readonly NotificationEvent[] Events = Enum.GetValues<NotificationEvent>();

    /// <summary>Every event with its workspace default, in the enum's order.</summary>
    public async Task<IReadOnlyList<NotificationDefaultDto>> GetDefaultsAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var defaults = await DefaultsAsync(ct);
        return Events.Select(e => new NotificationDefaultDto(e, defaults[e])).ToList();
    }

    /// <param name="eventName">From the route: parsed after the permission check, so a non-admin learns nothing from it.</param>
    public async Task<IReadOnlyList<NotificationDefaultDto>> SetDefaultAsync(string eventName, bool enabled, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var notificationEvent = ParseEvent(eventName);
        // An update first; a missing row is added. Two admins at once: the loser's insert hits the key and updates instead.
        if (await db.NotificationDefaults.Where(d => d.Event == notificationEvent)
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.Enabled, enabled), ct) == 0)
            await InsertOrUpdateAsync(new NotificationDefault { Event = notificationEvent, Enabled = enabled },
                () => db.NotificationDefaults.Where(d => d.Event == notificationEvent)
                    .ExecuteUpdateAsync(s => s.SetProperty(d => d.Enabled, enabled), CancellationToken.None), ct);
        return await GetDefaultsAsync(ct);
    }

    /// <summary>The caller's own choices, each with the default it falls back to.</summary>
    public async Task<IReadOnlyList<NotificationPreferenceDto>> GetMineAsync(CancellationToken ct)
    {
        var userId = currentUser.UserId!.Value;
        var defaults = await DefaultsAsync(ct);
        var mine = await db.UserNotificationPreferences.AsNoTracking().Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => p.Event, p => p.Enabled, ct);
        return Events.Select(e => new NotificationPreferenceDto(e, mine.TryGetValue(e, out var on) ? on : null, defaults[e])).ToList();
    }

    /// <summary>On, off, or null to follow the workspace default again (the DELETE endpoint).</summary>
    public async Task<IReadOnlyList<NotificationPreferenceDto>> SetMineAsync(string eventName, bool? enabled, CancellationToken ct)
    {
        var notificationEvent = ParseEvent(eventName);
        var userId = currentUser.UserId!.Value;
        var mine = db.UserNotificationPreferences.Where(p => p.UserId == userId && p.Event == notificationEvent);
        if (enabled is not { } on)
            await mine.ExecuteDeleteAsync(ct);
        else if (await mine.ExecuteUpdateAsync(s => s.SetProperty(p => p.Enabled, on), ct) == 0)
            await InsertOrUpdateAsync(new UserNotificationPreference { UserId = userId, Event = notificationEvent, Enabled = on },
                () => mine.ExecuteUpdateAsync(s => s.SetProperty(p => p.Enabled, on), CancellationToken.None), ct);
        return await GetMineAsync(ct);
    }

    /// <summary>
    /// Of <paramref name="userIds"/>, those who get <paramref name="notificationEvent"/>: their own choice, else
    /// the workspace default. No permission check: for the services that send notifications, not for endpoints.
    /// </summary>
    public async Task<IReadOnlySet<Guid>> WhoWantsAsync(IReadOnlyCollection<Guid> userIds, NotificationEvent notificationEvent,
        CancellationToken ct)
    {
        if (userIds.Count == 0)
            return new HashSet<Guid>();
        var fallback = await db.NotificationDefaults.Where(d => d.Event == notificationEvent)
            .Select(d => (bool?)d.Enabled).SingleOrDefaultAsync(ct) ?? NotificationDefault.BuiltIn(notificationEvent);
        var choices = await db.UserNotificationPreferences
            .Where(p => p.Event == notificationEvent && userIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.Enabled, ct);
        return userIds.Where(id => choices.TryGetValue(id, out var on) ? on : fallback).ToHashSet();
    }

    private static readonly Dictionary<string, NotificationEvent> ByName = Events.ToDictionary(e => e.ToString(), StringComparer.Ordinal);

    /// <summary>
    /// A route value as an event: its exact name only (Enum.TryParse would also take "1", "Assigned,Commented"
    /// and padded names). Anything else is 404.
    /// </summary>
    public static NotificationEvent ParseEvent(string value) =>
        ByName.TryGetValue(value, out var e) ? e : throw new NotFoundException("NOTIFICATION_EVENT_NOT_FOUND", "There is no such notification.");

    private async Task<Dictionary<NotificationEvent, bool>> DefaultsAsync(CancellationToken ct)
    {
        var stored = await db.NotificationDefaults.AsNoTracking().ToDictionaryAsync(d => d.Event, d => d.Enabled, ct);
        return Events.ToDictionary(e => e, e => stored.TryGetValue(e, out var on) ? on : NotificationDefault.BuiltIn(e));
    }

    private async Task InsertOrUpdateAsync<T>(T row, Func<Task<int>> update, CancellationToken ct) where T : class
    {
        db.Entry(row).State = EntityState.Added;
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            db.Entry(row).State = EntityState.Detached;
            if (await update() == 0)
                throw;
        }
    }
}
