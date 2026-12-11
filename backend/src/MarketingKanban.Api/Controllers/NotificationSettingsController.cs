using System.ComponentModel.DataAnnotations;
using MarketingKanban.Api.Authorization;
using MarketingKanban.Application.Notifications;
using MarketingKanban.Domain.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

public sealed record NotificationDefaultRequest([Required] bool? Enabled);

/// <summary>On or off; following the default again is DELETE, so a body without the field can't reset a choice.</summary>
public sealed record NotificationPreferenceRequest([Required] bool? Enabled);

/// <summary>Notification defaults (Workspace Admin) and each user's own choices (business-rules#Notifications).</summary>
public sealed class NotificationSettingsController(NotificationPreferenceService preferences) : ApiControllerBase
{
    [HttpGet("api/settings/notifications")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<IReadOnlyList<NotificationDefaultDto>> Defaults(CancellationToken ct) => preferences.GetDefaultsAsync(ct);

    [HttpPut("api/settings/notifications/{notificationEvent}")]
    [RequiresPermission(Permission.WorkspaceManageSettings)]
    public Task<IReadOnlyList<NotificationDefaultDto>> SetDefault(string notificationEvent, NotificationDefaultRequest request,
        CancellationToken ct) =>
        preferences.SetDefaultAsync(notificationEvent, request.Enabled!.Value, ct);

    /// <summary>Everyone's own: no permission beyond being signed in.</summary>
    [HttpGet("api/me/notifications")]
    [Authorize]
    public Task<IReadOnlyList<NotificationPreferenceDto>> Mine(CancellationToken ct) => preferences.GetMineAsync(ct);

    [HttpPut("api/me/notifications/{notificationEvent}")]
    [Authorize]
    public Task<IReadOnlyList<NotificationPreferenceDto>> SetMine(string notificationEvent, NotificationPreferenceRequest request,
        CancellationToken ct) =>
        preferences.SetMineAsync(notificationEvent, request.Enabled!.Value, ct);

    /// <summary>Forget your choice: follow the workspace default again.</summary>
    [HttpDelete("api/me/notifications/{notificationEvent}")]
    [Authorize]
    public Task<IReadOnlyList<NotificationPreferenceDto>> ResetMine(string notificationEvent, CancellationToken ct) =>
        preferences.SetMineAsync(notificationEvent, null, ct);
}
