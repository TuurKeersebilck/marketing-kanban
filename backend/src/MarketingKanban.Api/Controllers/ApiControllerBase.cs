using MarketingKanban.Application.Abstractions;
using Microsoft.AspNetCore.Mvc;

namespace MarketingKanban.Api.Controllers;

/// <summary>
/// Base for every API controller. Controllers stay thin: validate HTTP input, call one service, return.
/// </summary>
[ApiController]
[Produces("application/json")]
public abstract class ApiControllerBase : ControllerBase
{
    /// <summary>
    /// The authenticated caller's id. Only use this on endpoints that require authentication;
    /// it throws when there is no authenticated user, which the auth middleware should have prevented.
    /// </summary>
    protected Guid CurrentUserId =>
        HttpContext.RequestServices.GetRequiredService<ICurrentUser>().UserId
        ?? throw new InvalidOperationException("CurrentUserId used on an endpoint that allows anonymous callers.");
}
