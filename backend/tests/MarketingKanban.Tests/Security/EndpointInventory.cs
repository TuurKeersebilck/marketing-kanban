using MarketingKanban.Api.Authorization;
using MarketingKanban.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MarketingKanban.Tests.Security;

/// <summary>One routable endpoint and how access to it is declared.</summary>
public sealed record EndpointAccess(string Route, string Access);

/// <summary>
/// Lists every endpoint the running app actually routes (controllers and minimal APIs alike, read
/// from the app's own EndpointDataSource) and describes its access from the endpoint metadata,
/// with ASP.NET Core's precedence: [AllowAnonymous] anywhere wins over any [Authorize].
/// </summary>
public static class EndpointInventory
{
    public const string Anonymous = "Anonymous";
    public const string Authenticated = "Authenticated";
    /// <summary>Neither [Authorize] nor [AllowAnonymous]: never allowed, access must be a decision.</summary>
    public const string Undeclared = "UNDECLARED";
    /// <summary>[AllowAnonymous] next to [RequiresPermission]: anonymous wins, so the permission is a lie.</summary>
    public const string AnonymousWithPermission = "INVALID: [AllowAnonymous] with [RequiresPermission]";

    /// <summary>The endpoints of the app as it runs in Production (no dev-only OpenAPI endpoint).</summary>
    public static IReadOnlyList<EndpointAccess> Read(ApiFactory? factory = null)
    {
        using var owned = factory is null ? new ApiFactory(ApiFactory.UnusedDatabase, "Production") : null;
        var source = (factory ?? owned!).Services.GetRequiredService<EndpointDataSource>();

        return source.Endpoints
            .OfType<RouteEndpoint>()
            .Select(e => new EndpointAccess(RouteOf(e), AccessOf(e)))
            .OrderBy(e => e.Route, StringComparer.Ordinal)
            .ToList();
    }

    private static string RouteOf(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
        var verb = methods is { Count: > 0 } ? string.Join(",", methods.Order()) : "ANY";
        return $"{verb} /{endpoint.RoutePattern.RawText?.TrimStart('/')}";
    }

    private static string AccessOf(Endpoint endpoint)
    {
        var permissions = endpoint.Metadata.GetOrderedMetadata<RequiresPermissionAttribute>()
            .Select(p => $"Permission:{p.Permission}")
            .Distinct()
            .Order()
            .ToList();

        if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            return permissions.Count > 0 ? AnonymousWithPermission : Anonymous;

        var authorize = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        if (authorize.Count == 0)
            return Undeclared;

        // [RequiresPermission] is itself an [Authorize] without policy: shown as its permission.
        var requirements = permissions.Concat(authorize
            .SelectMany(a => new[]
            {
                string.IsNullOrWhiteSpace(a.Policy) ? null : $"Policy:{a.Policy}",
                string.IsNullOrWhiteSpace(a.Roles) ? null : $"Roles:{a.Roles}",
                string.IsNullOrWhiteSpace(a.AuthenticationSchemes) ? null : $"Schemes:{a.AuthenticationSchemes}",
            })
            .OfType<string>())
            .Distinct()
            .Order()
            .ToList();

        return requirements.Count == 0 ? Authenticated : string.Join(" + ", requirements);
    }
}
