using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MarketingKanban.Api.Controllers;

/// <summary>
/// For actions that read the form themselves: without the form value providers, MVC doesn't read the body
/// for model binding first. That read turns Kestrel's "request body too large" into a 400
/// VALIDATION_FAILED; read in the action it reaches the middleware as 413 FILE_TOO_LARGE.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DisableFormValueModelBindingAttribute : Attribute, IResourceFilter
{
    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var factories = context.ValueProviderFactories;
        factories.RemoveType<FormValueProviderFactory>();
        factories.RemoveType<FormFileValueProviderFactory>();
        factories.RemoveType<JQueryFormValueProviderFactory>();
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
