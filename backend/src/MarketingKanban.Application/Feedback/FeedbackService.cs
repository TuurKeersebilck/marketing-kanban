using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Feedback;

public sealed record FeedbackRow(Guid Id, FeedbackType Type, string Summary, string Reporter, DateTimeOffset CreatedAt, bool IsDone);
/// <param name="Open">All open ones, also when <paramref name="Reports"/> holds only the newest.</param>
public sealed record FeedbackList(int Open, int Total, IReadOnlyList<FeedbackRow> Reports);
public sealed record FeedbackAnswerDto(FeedbackQuestion Question, string Text);
public sealed record FeedbackDetails(Guid Id, FeedbackType Type, string Summary, string Reporter, DateTimeOffset CreatedAt, string AppVersion, bool IsDone, IReadOnlyList<FeedbackAnswerDto> Answers);

/// <summary>
/// Problems with the app and wishes for it (business-rules#Feedback): anyone with a connected AI assistant sends them,
/// admins read them. Everything in a report is someone else's text: plain, never HTML.
/// </summary>
public sealed class FeedbackService(IAppDbContext db, IAccessService access, ICurrentUser currentUser, WorkspaceClock clock, TimeProvider time)
{
    public const int PageSize = 200;

    /// <summary>All projects get their version from backend/Directory.Build.props.</summary>
    public static string AppVersion { get; } = typeof(FeedbackService).Assembly.GetName().Version!.ToString(3);

    /// <param name="ask">What to ask the person per question, for the refusal: the caller knows its own names for them.</param>
    public async Task SendAsync(FeedbackType type, string? summary, IReadOnlyDictionary<FeedbackQuestion, string?> answers,
        Func<FeedbackQuestion, (string Field, string Ask)> ask, CancellationToken ct)
    {
        var me = currentUser.UserId ?? throw new UnauthorizedException("UNAUTHORIZED", "You need to sign in.");
        var line = FeedbackReport.Clean(summary, singleLine: true);
        var texts = answers.ToDictionary(a => a.Key, a => FeedbackReport.Clean(a.Value));
        var required = FeedbackReport.Required(type);
        var errors = new Dictionary<string, string[]>();
        if (line.Length < FeedbackReport.MinSummaryLength)
            errors["summary"] = ["Say in one line what it is about."];
        else if (line.Length > FeedbackReport.MaxSummaryLength)
            errors["summary"] = [$"Use at most {FeedbackReport.MaxSummaryLength} characters."];
        foreach (var question in Enum.GetValues<FeedbackQuestion>())
        {
            var text = texts.GetValueOrDefault(question, "");
            if (text.Length < required.GetValueOrDefault(question))
                errors[ask(question).Field] = [ask(question).Ask];
            else if (text.Length > FeedbackReport.MaxAnswerLength)
                errors[ask(question).Field] = [$"Use at most {FeedbackReport.MaxAnswerLength} characters."];
        }
        if (errors.Count > 0)
            throw new ValidationException("FEEDBACK_INCOMPLETE", "Not sent: this isn't clear enough to act on yet. Ask the user, don't fill it in for them.", errors);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The row of the sender as a lock, so parallel reports can't pass the limit together.
        await db.Users.Where(u => u.Id == me).ExecuteUpdateAsync(s => s.SetProperty(u => u.DisplayName, u => u.DisplayName), ct);
        var (now, zone, today) = (time.GetUtcNow(), await clock.ZoneAsync(ct), await clock.TodayAsync(ct));
        var recent = await db.FeedbackReports.Where(r => r.ReporterId == me && r.CreatedAt > now.AddHours(-30)).Select(r => r.CreatedAt).ToListAsync(ct);
        if (recent.Count(at => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime) == today) >= FeedbackReport.MaxPerDay)
            throw new TooManyRequestsException("FEEDBACK_LIMIT", $"Not sent: one person can send {FeedbackReport.MaxPerDay} reports a day. Try again tomorrow.");
        db.FeedbackReports.Add(new FeedbackReport
        {
            Id = Guid.NewGuid(), Type = type, Summary = line, ReporterId = me, CreatedAt = now, AppVersion = AppVersion,
            Answers = [.. texts.Where(t => t.Value.Length > 0).Select(t => new FeedbackAnswer { Question = t.Key, Text = t.Value })],
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> CountOpenAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        return await db.FeedbackReports.CountAsync(r => r.DoneAt == null, ct);
    }

    /// <summary>The newest ones, without their answers.</summary>
    public async Task<FeedbackList> ListAsync(bool done, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var open = await db.FeedbackReports.CountAsync(r => r.DoneAt == null, ct);
        var reports = await db.FeedbackReports.AsNoTracking().Where(r => done ? r.DoneAt != null : r.DoneAt == null)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).Take(PageSize)
            .Select(r => new FeedbackRow(r.Id, r.Type, r.Summary, r.Reporter.DisplayName, r.CreatedAt, r.DoneAt != null)).ToListAsync(ct);
        return new FeedbackList(open, done ? await db.FeedbackReports.CountAsync(r => r.DoneAt != null, ct) : open, reports);
    }

    public async Task<FeedbackDetails> GetAsync(Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var r = await db.FeedbackReports.AsNoTracking().Include(r => r.Answers).Include(r => r.Reporter).SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw NotFound();
        return new FeedbackDetails(r.Id, r.Type, r.Summary, r.Reporter.DisplayName, r.CreatedAt, r.AppVersion, r.DoneAt is not null,
            [.. r.Answers.OrderBy(a => a.Question).Select(a => new FeedbackAnswerDto(a.Question, a.Text))]);
    }

    /// <summary>Doing it twice changes nothing.</summary>
    public async Task SetDoneAsync(Guid id, bool done, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        DateTimeOffset? at = done ? time.GetUtcNow() : null;
        if (await db.FeedbackReports.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.DoneAt, r => done ? r.DoneAt ?? at : null), ct) == 0)
            throw NotFound();
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        if (await db.FeedbackReports.Where(r => r.Id == id).ExecuteDeleteAsync(ct) == 0)
            throw NotFound();
    }

    private static NotFoundException NotFound() => new("FEEDBACK_NOT_FOUND", "This report doesn't exist anymore.");
}
