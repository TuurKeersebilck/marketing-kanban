using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// Test-only sign-in: a request with header <c>X-Test-User: {guid}</c> is authenticated as that
/// user (the "sub" claim, like the real JWT). For tests of permissions and services; tests of login
/// itself use the real cookie (#7).
/// </summary>
public static class TestAuthentication
{
    public const string Scheme = "Test";
    public const string Header = "X-Test-User";
    /// <summary>Optional: the session id the app's cookie would carry, for tests about sessions ending.</summary>
    public const string SessionHeader = "X-Test-Session";

    public static IServiceCollection AddTestAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, Handler>(Scheme, _ => { });
        // Replaces the app's cookie as the default, whatever order the registrations ran in.
        services.PostConfigure<AuthenticationOptions>(o =>
        {
            o.DefaultScheme = Scheme;
            o.DefaultAuthenticateScheme = Scheme;
            o.DefaultChallengeScheme = Scheme;
        });
        return services;
    }

    public static HttpClient As(this HttpClient client, Guid userId)
    {
        client.DefaultRequestHeaders.Remove(Header);
        client.DefaultRequestHeaders.Add(Header, userId.ToString());
        return client;
    }

    private sealed class Handler(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Header, out var value) || !Guid.TryParse(value, out var id))
                return Task.FromResult(AuthenticateResult.NoResult());

            var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], TestAuthentication.Scheme);
            if (Request.Headers.TryGetValue(SessionHeader, out var session) && Guid.TryParse(session, out var sessionId))
                identity.AddClaim(new Claim(MarketingKanban.Api.Authorization.AuthCookie.SessionClaim, sessionId.ToString()));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), TestAuthentication.Scheme)));
        }
    }
}
