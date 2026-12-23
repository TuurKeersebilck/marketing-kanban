using MarketingKanban.Api.Contracts;
using MarketingKanban.Application.Auth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace MarketingKanban.Api.Authorization;

/// <summary>
/// The action exists only when the installation signs people in this way (#200); otherwise 404. A resource filter,
/// so it answers before the request body is read.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class ForSignInMethodAttribute(SignInMethod method) : Attribute, IResourceFilter
{
    public SignInMethod Method => method;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        if (context.HttpContext.RequestServices.GetRequiredService<SignInSettings>().Method != method)
            context.Result = new NotFoundObjectResult(new ErrorResponse("SIGN_IN_METHOD_OFF", "This installation signs in another way. Reload the page."));
    }

    public void OnResourceExecuted(ResourceExecutedContext context) { }
}
