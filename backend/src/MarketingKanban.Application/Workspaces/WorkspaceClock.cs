using MarketingKanban.Application.Abstractions;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Workspaces;

/// <summary>
/// "Today" and the zone it is in, from the workspace timezone (business-rules: reminders, recurring tickets
/// and the due date use it). Scoped: the zone is read once per scope.
/// </summary>
public sealed class WorkspaceClock(IAppDbContext db, TimeProvider time)
{
    private TimeZoneInfo? _zone;

    public async Task<TimeZoneInfo> ZoneAsync(CancellationToken ct)
    {
        if (_zone is not null)
            return _zone;
        var id = await db.Workspaces.Where(w => w.Id == Workspace.SingletonId).Select(w => w.TimeZone).SingleOrDefaultAsync(ct);
        return _zone = id is not null && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    public async Task<DateOnly> TodayAsync(CancellationToken ct) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), await ZoneAsync(ct)).DateTime);
}
