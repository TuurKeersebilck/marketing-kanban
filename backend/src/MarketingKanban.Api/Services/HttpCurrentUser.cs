using System.Security.Claims;
using MarketingKanban.Application.Abstractions;

namespace MarketingKanban.Api.Services;

/// <summary>
/// Reads the caller's id from the authenticated principal: the "sub" claim of the JWT in the auth cookie
/// (the cookie and JWT validation arrive with the auth issue). JwtBearer maps "sub" to NameIdentifier by default.
/// </summary>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    public Guid? UserId
    {
        get
        {
            var principal = accessor.HttpContext?.User;
            if (principal?.Identity?.IsAuthenticated != true)
                return null;

            var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub");
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }
}
