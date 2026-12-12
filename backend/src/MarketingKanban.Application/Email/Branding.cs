using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace MarketingKanban.Application.Email;

/// <summary>The workspace name and absolute logo URL for the email header.</summary>
public sealed record EmailBranding(string Name, string? LogoUrl);

/// <summary>Reads the workspace's name and logo for emails, once per request.</summary>
public sealed class Branding(IAppDbContext db, AppLinks links)
{
    private EmailBranding? _cached;

    public async Task<EmailBranding> GetAsync(CancellationToken ct)
    {
        if (_cached is not null)
            return _cached;
        var w = await db.Workspaces.AsNoTracking().Where(w => w.Id == Workspace.SingletonId)
            .Select(w => new { w.Name, HasLogo = w.LogoContentType != null, w.LogoVersion }).SingleAsync(ct);
        return _cached = new EmailBranding(w.Name, w.HasLogo ? links.Absolute(WorkspaceService.LogoPath(w.LogoVersion)) : null);
    }
}
