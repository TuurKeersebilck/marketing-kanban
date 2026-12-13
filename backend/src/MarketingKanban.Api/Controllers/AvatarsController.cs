using MarketingKanban.Application.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace MarketingKanban.Api.Controllers;

/// <summary>Profile pictures (#139); set and removed by their owner through PUT/DELETE /api/auth/me/avatar.</summary>
public sealed class AvatarsController(AccountService account) : ApiControllerBase
{
    /// <summary>
    /// Served like an inline attachment image (security#Attachments): only png, jpeg or webp from the first bytes,
    /// nosniff and a sandbox CSP. The URL carries the version, so a matching one is cached for good (privately:
    /// it needs a session); any other version is revalidated.
    /// </summary>
    [HttpGet("api/users/{userId:guid}/avatar")]
    [Authorize]
    public async Task<IActionResult> Avatar(Guid userId, [FromQuery] int? v, CancellationToken ct)
    {
        var (content, contentType, version) = await account.GetAvatarAsync(userId, ct);
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        Response.Headers[HeaderNames.ContentSecurityPolicy] = "sandbox; default-src 'none'";
        Response.Headers[HeaderNames.CacheControl] = v == version ? "private, max-age=31536000, immutable" : "private, no-cache";
        return File(content, contentType);
    }
}
