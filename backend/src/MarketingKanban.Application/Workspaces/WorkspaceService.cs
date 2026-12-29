using MarketingKanban.Application.Authorization;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Authorization;
using MarketingKanban.Domain.Entities;
using MarketingKanban.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Workspaces;

/// <summary>
/// What anyone may see, also before signing in: the login page and emails show it. Read on every visit, so it only says
/// whether there is a privacy notice or terms (#239), never their text.
/// </summary>
public sealed record WorkspaceInfo(string Name, string? LogoUrl, bool GoogleSignIn, bool HasPrivacyNotice, bool HasTerms);

public sealed record WorkspaceSettings(string Name, string TimeZone, string? LogoUrl, bool McpEnabled);

public sealed record WorkspaceLogo(byte[] Content, string ContentType, int Version);

/// <summary>Name, timezone and logo of the single workspace. Changing them needs WorkspaceManageSettings.</summary>
public sealed class WorkspaceService(IAppDbContext db, IAccessService access, SignInSettings signIn)
{
    public const int MaxLogoBytes = 2 * 1024 * 1024;
    public const int MaxNameLength = 100;

    public async Task<WorkspaceInfo> GetInfoAsync(CancellationToken ct)
    {
        var w = await Current().Select(w => new
        {
            w.Name,
            HasLogo = w.LogoContentType != null,
            w.LogoVersion,
            HasPrivacyNotice = db.LegalTexts.Any(t => t.Kind == LegalTextKind.Privacy),
            HasTerms = db.LegalTexts.Any(t => t.Kind == LegalTextKind.Terms),
        }).SingleAsync(ct);
        return new WorkspaceInfo(w.Name, w.HasLogo ? LogoPath(w.LogoVersion) : null, signIn.HasGoogle, w.HasPrivacyNotice, w.HasTerms);
    }

    public async Task<WorkspaceSettings> GetSettingsAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        return await ReadSettingsAsync(ct);
    }

    public async Task<WorkspaceSettings> UpdateAsync(string name, string timeZone, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        name = name.Trim();
        timeZone = timeZone.Trim();

        var errors = new Dictionary<string, string[]>();
        if (name.Length is 0 or > MaxNameLength)
            errors["name"] = [$"Use 1 to {MaxNameLength} characters."];
        if (!IsValidTimeZone(timeZone))
            errors["timeZone"] = ["Choose a timezone from the list."];
        if (errors.Count > 0)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.", errors);

        await Current().ExecuteUpdateAsync(s => s.SetProperty(w => w.Name, name).SetProperty(w => w.TimeZone, timeZone), ct);
        return await ReadSettingsAsync(ct);
    }

    /// <summary>
    /// Lets people connect AI assistants, or not (#156). Off blocks every connection at once; they are kept, so
    /// turning it on again brings them back.
    /// </summary>
    public async Task<WorkspaceSettings> SetMcpEnabledAsync(bool enabled, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        await Current().ExecuteUpdateAsync(s => s.SetProperty(w => w.McpEnabled, enabled), ct);
        return await ReadSettingsAsync(ct);
    }

    /// <summary>The type comes from the file's first bytes, never from the client's content type or name.</summary>
    public async Task<WorkspaceSettings> SetLogoAsync(Stream content, long length, CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        if (length > MaxLogoBytes)
            throw LogoInvalid("The logo can be at most 2 MB.");

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length is 0 or > MaxLogoBytes)
            throw LogoInvalid(buffer.Length == 0 ? "The file is empty." : "The logo can be at most 2 MB.");
        var bytes = buffer.ToArray();
        var type = SniffImageType(bytes) ?? throw LogoInvalid("Use a PNG, JPEG or WebP image.");

        await Current().ExecuteUpdateAsync(s => s
            .SetProperty(w => w.Logo, bytes)
            .SetProperty(w => w.LogoContentType, type)
            .SetProperty(w => w.LogoVersion, w => w.LogoVersion + 1), ct);
        return await ReadSettingsAsync(ct);
    }

    public async Task<WorkspaceSettings> RemoveLogoAsync(CancellationToken ct)
    {
        await access.RequireAsync(Permission.WorkspaceManageSettings, ct);
        await Current().ExecuteUpdateAsync(s => s
            .SetProperty(w => w.Logo, (byte[]?)null)
            .SetProperty(w => w.LogoContentType, (string?)null)
            .SetProperty(w => w.LogoVersion, w => w.LogoVersion + 1), ct);
        return await ReadSettingsAsync(ct);
    }

    public async Task<WorkspaceLogo> GetLogoAsync(CancellationToken ct)
    {
        var logo = await Current().Where(w => w.Logo != null && w.LogoContentType != null)
            .Select(w => new WorkspaceLogo(w.Logo!, w.LogoContentType!, w.LogoVersion)).SingleOrDefaultAsync(ct);
        return logo ?? throw new NotFoundException("LOGO_NOT_FOUND", "There is no logo.");
    }

    /// <summary>IANA ids only ("Europe/Brussels", "UTC"), as the browser's timezone list offers them.</summary>
    public static bool IsValidTimeZone(string id) =>
        id.Length is > 0 and <= 64 && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz) && tz.HasIanaId;

    /// <summary>png, jpeg or webp by magic bytes; null for anything else (svg, gif, html, ...).</summary>
    public static string? SniffImageType(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return "image/png";
        if (b.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }

    /// <summary>Relative; versioned so a changed logo is never served from a cache.</summary>
    public static string LogoPath(int version) => $"/api/workspace/logo?v={version}";

    private async Task<WorkspaceSettings> ReadSettingsAsync(CancellationToken ct)
    {
        var w = await Current().Select(w => new { w.Name, w.TimeZone, HasLogo = w.LogoContentType != null, w.LogoVersion, w.McpEnabled }).SingleAsync(ct);
        return new WorkspaceSettings(w.Name, w.TimeZone, w.HasLogo ? LogoPath(w.LogoVersion) : null, w.McpEnabled);
    }

    private IQueryable<Workspace> Current() => db.Workspaces.Where(w => w.Id == Workspace.SingletonId);

    private static ValidationException LogoInvalid(string message) =>
        new("LOGO_INVALID", message, new Dictionary<string, string[]> { ["logo"] = [message] });
}
