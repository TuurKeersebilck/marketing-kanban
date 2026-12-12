using MarketingKanban.Application.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>The caller's own notifications under the bell (#95): no permission beyond being signed in.</summary>
public sealed class InboxController(InboxService inbox) : ApiControllerBase
{
    [HttpGet("api/me/inbox")]
    [Authorize]
    public Task<InboxDto> Get(CancellationToken ct) => inbox.GetAsync(ct);

    /// <summary>Reads this one and every other unread one about the same ticket.</summary>
    [HttpPost("api/me/inbox/{id:guid}/read")]
    [Authorize]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct)
    {
        await inbox.MarkReadAsync(id, ct);
        return NoContent();
    }

    [HttpPost("api/me/inbox/read-all")]
    [Authorize]
    public async Task<IActionResult> ReadAll(CancellationToken ct)
    {
        await inbox.MarkAllReadAsync(ct);
        return NoContent();
    }
}
