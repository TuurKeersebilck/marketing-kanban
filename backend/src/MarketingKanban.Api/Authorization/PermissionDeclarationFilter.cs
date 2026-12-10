using MarketingKanban.Application.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace MarketingKanban.Api.Authorization;

/// <summary>
/// After a successful action, every permission in its [RequiresPermission] must have been granted
/// by IAccessService.RequireAsync during the request. In Development (local runs and the tests) a
/// mismatch fails the request (500), so tests catch it; everywhere else it is logged as an error and
/// the response stands, because the action's side effects have already happened.
/// Failed actions (4xx, exceptions) are skipped: a check that threw is a check that ran.
/// </summary>
public sealed class PermissionDeclarationFilter(
    IPermissionAudit audit,
    IWebHostEnvironment environment,
    ILogger<PermissionDeclarationFilter> logger) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var executed = await next();

        var declared = context.ActionDescriptor.EndpointMetadata
            .OfType<RequiresPermissionAttribute>()
            .Select(a => a.Permission)
            .Distinct()
            .ToList();
        if (declared.Count == 0 || executed.Exception is not null || !IsSuccess(executed.Result))
            return;

        var missing = declared.Except(audit.Granted).ToList();
        if (missing.Count == 0)
            return;

        var message =
            $"{context.ActionDescriptor.DisplayName} declares [RequiresPermission({string.Join(", ", missing)})] " +
            "but succeeded without IAccessService.RequireAsync granting it. Check the permission in the service, " +
            "or fix the declaration.";

        if (environment.IsDevelopment())
            throw new InvalidOperationException(message);

        logger.LogError("Permission declaration drift: {Message}", message);
    }

    private static bool IsSuccess(IActionResult? result) => result switch
    {
        IStatusCodeActionResult { StatusCode: >= 400 } => false,
        // Problem() / ValidationProblem() can leave StatusCode unset and carry it in the body.
        ObjectResult { StatusCode: null, Value: ProblemDetails { Status: >= 400 } } => false,
        _ => true,
    };
}
