using MarketingKanban.Api.Contracts;
using MarketingKanban.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MarketingKanban.Api.Authorization;

/// <summary>
/// The action exists only when this installation offers Google (#200); otherwise 404. A resource filter, so it
/// answers before the request body is read.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NeedsGoogleSignInAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<SignInSettings>().HasGoogle)
            context.Result = new NotFoundObjectResult(new ErrorResponse("GOOGLE_SIGN_IN_OFF", "Signing in with Google isn't set up here. Use your email address and password."));
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
