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
    public async Task<IReadOnlyList<LegalTextDto>> SaveAsync(string kind, string? html, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        var wanted = Parse(kind);
        var body = sanitizer.SanitizeLegalText(html);
        if (body?.Length > LegalText.MaxLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { ["body"] = ["This text is too long."] });

        if (body is null)
        {
            await db.LegalTexts.Where(t => t.Kind == wanted).ExecuteDeleteAsync(ct);
            return await AllAsync(ct);
        }

        var text = await db.LegalTexts.SingleOrDefaultAsync(t => t.Kind == wanted, ct);
        if (text is null)
            db.LegalTexts.Add(text = new LegalText { Kind = wanted });
        if (text.Body != body)
        {
            text.Body = body;
            text.ChangedAt = time.GetUtcNow();
        }
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || db.IsUniqueViolation(ex))
        {
            // Another admin added or removed it at the same moment.
            throw new ConflictException("LEGAL_TEXT_CHANGED", "Someone else changed this text just now. Copy yours, reload the page and try again.");
        }
        return await AllAsync(ct);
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

    private static NotFoundException NotFound() => new("LEGAL_TEXT_NOT_FOUND", "There is no such text here.");
}
