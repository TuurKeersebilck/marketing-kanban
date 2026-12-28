using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Authorization;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Workspaces;

public sealed record LegalTextDto(LegalTextKind Kind, string Body, DateTimeOffset ChangedAt);

/// <summary>The privacy notice and the terms of use (#239). Reading is public, changing needs WorkspaceManageSettings.</summary>
public sealed class LegalTextService(IAppDbContext db, IAccessService access, IDescriptionSanitizer sanitizer, TimeProvider time)
{
    /// <summary>For anyone, also without an account.</summary>
    public async Task<LegalTextDto> GetAsync(string kind, CancellationToken ct)
    {
        var wanted = Parse(kind);
        return await db.LegalTexts.Where(t => t.Kind == wanted)
            .Select(t => new LegalTextDto(t.Kind, t.Body, t.ChangedAt)).SingleOrDefaultAsync(ct) ?? throw NotFound();
    }

    /// <summary>The ones that exist, for Settings.</summary>
    public async Task<IReadOnlyList<LegalTextDto>> GetAllAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        return await AllAsync(ct);
    }

    /// <summary>Public at once. An empty text takes the page and the links to it away. Returns the ones that exist now.</summary>
    /// <param name="changedAt">Of the text this one started from, null for none: a newer one is never overwritten unseen.</param>
    public async Task<IReadOnlyList<LegalTextDto>> SaveAsync(string kind, string? html, DateTimeOffset? changedAt, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var wanted = Parse(kind);
        var body = sanitizer.SanitizeLegalText(html);
        if (body?.Length > LegalText.MaxLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["body"] = ["This text is too long."] });

        var current = await db.LegalTexts.AsNoTracking().SingleOrDefaultAsync(t => t.Kind == wanted, ct);
        if (current?.ChangedAt != changedAt)
            throw Changed();
        if (current?.Body == body)
            return await AllAsync(ct);

        if (current is null)
        {
            db.LegalTexts.Add(new LegalText { Kind = wanted, Body = body!, ChangedAt = time.GetUtcNow() });
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (db.IsUniqueViolation(ex))
            {
                throw Changed(); // added by someone else since the check above
            }
            return await AllAsync(ct);
        }

        // Only the text that was checked: one saved since then has another date.
        var checkedText = db.LegalTexts.Where(t => t.Kind == wanted && t.ChangedAt == current.ChangedAt);
        var saved = body is null
            ? await checkedText.ExecuteDeleteAsync(ct)
            : await checkedText.ExecuteUpdateAsync(s => s.SetProperty(t => t.Body, body).SetProperty(t => t.ChangedAt, time.GetUtcNow()), ct);
        return saved == 0 ? throw Changed() : await AllAsync(ct);
    }

    private async Task<IReadOnlyList<LegalTextDto>> AllAsync(CancellationToken ct) =>
        await db.LegalTexts.AsNoTracking().OrderBy(t => t.Kind).Select(t => new LegalTextDto(t.Kind, t.Body, t.ChangedAt)).ToListAsync(ct);

    /// <summary>As in the address of its page: "privacy" or "terms".</summary>
    private static LegalTextKind Parse(string kind) => kind.ToLowerInvariant() switch
    {
        "privacy" => LegalTextKind.Privacy,
        "terms" => LegalTextKind.Terms,
        _ => throw NotFound(),
    };

    private static ConflictException Changed() =>
        new("LEGAL_TEXT_CHANGED", "Someone else changed this text meanwhile. Copy yours, reload the page and try again.");

    private static NotFoundException NotFound() => new("LEGAL_TEXT_NOT_FOUND", "There is no such text here.");
}
