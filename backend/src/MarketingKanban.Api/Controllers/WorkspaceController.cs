using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Workspaces;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace MarketingKanban.Api.Controllers;

public sealed record UpdateWorkspaceRequest(
    [Required, MaxLength(WorkspaceService.MaxNameLength)] string? Name,
    [Required, MaxLength(64)] string? TimeZone);

public sealed record McpSettingsRequest([Required] bool? Enabled);

public sealed class WorkspaceController(WorkspaceService workspace) : ApiControllerBase
{
    /// <summary>Name and logo for the sidebar, the login page and emails.</summary>
    [HttpGet("api/workspace")]
    [AllowAnonymous]
    public Task<WorkspaceInfo> Get(CancellationToken ct) => workspace.GetInfoAsync(ct);

    /// <summary>
    /// The logo bytes. Anonymous because mail clients load it from emails. Only png, jpeg and webp
    /// are ever stored (checked by their bytes), served with nosniff. The versioned URL (?v=) may be
    /// cached for good; any other URL is revalidated.
    /// </summary>
    [HttpGet("api/workspace/logo")]
    [AllowAnonymous]
    public async Task<IActionResult> Logo([FromQuery] int? v, CancellationToken ct)
    {
        var logo = await workspace.GetLogoAsync(ct);
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        Response.Headers[HeaderNames.CacheControl] = v == logo.Version ? "public, max-age=31536000, immutable" : "no-cache";
        return File(logo.Content, logo.ContentType);
    }

    [HttpGet("api/settings/workspace")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<WorkspaceSettings> GetSettings(CancellationToken ct) => workspace.GetSettingsAsync(ct);

    [HttpPut("api/settings/workspace")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<WorkspaceSettings> Update(UpdateWorkspaceRequest request, CancellationToken ct) =>
        workspace.UpdateAsync(request.Name!, request.TimeZone!, ct);

    /// <summary>multipart/form-data with one file field "logo". The request limit leaves room for the multipart framing.</summary>
    [HttpPut("api/settings/workspace/logo")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    [RequestSizeLimit(WorkspaceService.MaxLogoBytes + 64 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = WorkspaceService.MaxLogoBytes + 64 * 1024)]
    public async Task<WorkspaceSettings> UploadLogo(IFormFile logo, CancellationToken ct)
    {
        await using var stream = logo.OpenReadStream();
        return await workspace.SetLogoAsync(stream, logo.Length, ct);
    }

    /// <summary>Whether people may connect AI assistants (#156).</summary>
    [HttpPut("api/settings/mcp")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<WorkspaceSettings> SetMcp(McpSettingsRequest request, CancellationToken ct) =>
        workspace.SetMcpEnabledAsync(request.Enabled!.Value, ct);

    [HttpDelete("api/settings/workspace/logo")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<WorkspaceSettings> RemoveLogo(CancellationToken ct) => workspace.RemoveLogoAsync(ct);
}
