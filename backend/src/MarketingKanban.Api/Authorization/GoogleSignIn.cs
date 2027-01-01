using System.Security.Claims;
using MarketingKanban.Application.Abstractions;
using MarketingKanban.Application.Auth;
using MarketingKanban.Domain.Exceptions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace MarketingKanban.Api.Authorization;

/// <summary>Why someone goes to Google: decides what happens when they come back.</summary>
public enum GoogleFlow
{
    Login,
    /// <summary>With the token from an invitation email: creates the account.</summary>
    Invite,
    /// <summary>With the token from a "Connect your Google account" email: an existing account.</summary>
    Connect,
}

/// <summary>
/// Sign in with Google (#200): the framework's OpenID Connect handler does the protocol (authorization code with
/// PKCE, state, nonce, ID token validation against Google's keys). This class adds what happens afterwards. Google's
/// own session or tokens are never kept: the result is our normal session cookie.
/// </summary>
public static class GoogleSignIn
{
    public const string Scheme = "Google";
    /// <summary>Registered with Google, together with APP_URL. Under /api, so the reverse proxy already passes it on.</summary>
    public const string CallbackPath = "/api/auth/google/callback";

    // In the state parameter, which is encrypted and signed with the Data Protection keys.
    private const string FlowKey = "mk.flow";
    private const string TokenKey = "mk.token";
    private const string ReturnToKey = "mk.returnTo";
    private const string ChooseAccountKey = "mk.chooseAccount";

    public static void AddGoogleSignIn(this AuthenticationBuilder builder, SignInSettings settings, AppLinks links) =>
        builder.AddOpenIdConnect(Scheme, o =>
        {
            o.Authority = "https://accounts.google.com";
            o.ClientId = settings.GoogleClientId;
            o.ClientSecret = settings.GoogleClientSecret;
            o.CallbackPath = CallbackPath;
            o.ResponseType = OpenIdConnectResponseType.Code;
            // A plain GET back to us, so the two short-lived cookies can stay SameSite=Lax. The default (a form
            // posted from Google's page) would need SameSite=None.
            o.ResponseMode = OpenIdConnectResponseMode.Query;
            // __Host- like the session cookie: another app on a sibling subdomain can't plant them, which would let
            // it finish a trip it started itself in someone else's browser.
            Harden(o.CorrelationCookie, CookiePrefix + "trip.");
            Harden(o.NonceCookie, CookiePrefix + "nonce.");
            o.UsePkce = true;
            o.Scope.Clear();
            o.Scope.Add("openid");
            o.Scope.Add("email");
            o.Scope.Add("profile");
            o.MapInboundClaims = false;
            o.SaveTokens = false;
            o.GetClaimsFromUserInfoEndpoint = false; // the ID token has everything we use
            o.DisableTelemetry = true;
            o.BackchannelTimeout = TimeSpan.FromSeconds(15);
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme; // required, but never used: OnTicketReceived signs in

            o.Events.OnRedirectToIdentityProvider = ctx =>
            {
                // From APP_URL, never from the request's Host header. The handler remembers it for the code exchange.
                ctx.ProtocolMessage.RedirectUri = links.Absolute(CallbackPath);
                if (ctx.Properties.Items.ContainsKey(ChooseAccountKey))
                    ctx.ProtocolMessage.Prompt = "select_account";
                return Task.CompletedTask;
            };
            o.Events.OnTicketReceived = CompleteAsync;
            o.Events.OnAccessDenied = ctx =>
            {
                Return(ctx.HttpContext, ctx.Properties, "GOOGLE_CANCELLED");
                ctx.HandleResponse();
                return Task.CompletedTask;
            };
            o.Events.OnRemoteFailure = ctx =>
            {
                // Only as properties, which the log keeps on one line: the text can come from the address. The type of
                // the innermost error tells a network problem from a refusal.
                Log(ctx.HttpContext).LogWarning("Google sign-in failed: {Reason} ({Cause})", ctx.Failure?.Message, ctx.Failure?.GetBaseException().GetType().Name);
                // This may not be the browser that started the trip, so never hand back the link's token here.
                if (Flow(ctx.Properties) == GoogleFlow.Login) Return(ctx.HttpContext, ctx.Properties, "GOOGLE_FAILED");
                else Return(ctx.HttpContext, null, "GOOGLE_LINK_RETRY");
                ctx.HandleResponse();
                return Task.CompletedTask;
            };
        });

    private const string CookiePrefix = "__Host-mk-google-";
    /// <summary>Two per trip, so four trips can be under way in different tabs.</summary>
    private const int MaxTripCookies = 8;

    /// <summary>
    /// Every trip leaves cookies until it comes back or 15 minutes pass, and they go along with every request. Someone
    /// who keeps pressing Back at Google would collect so many that nginx refuses the whole app: drop them in time.
    /// </summary>
    public static void ForgetOldTrips(HttpContext http)
    {
        var trips = http.Request.Cookies.Keys.Where(k => k.StartsWith(CookiePrefix, StringComparison.Ordinal)).ToList();
        if (trips.Count < MaxTripCookies) return;
        foreach (var name in trips)
            http.Response.Cookies.Delete(name, new CookieOptions { Path = "/", Secure = true, HttpOnly = true, SameSite = SameSiteMode.Lax });
    }

    private static void Harden(CookieBuilder cookie, string name)
    {
        cookie.Name = name;
        cookie.Path = "/";
        cookie.HttpOnly = true;
        cookie.SameSite = SameSiteMode.Lax;
        cookie.SecurePolicy = CookieSecurePolicy.Always;
    }

    public const int MaxReturnTo = 4000;

    public static AuthenticationProperties Properties(GoogleFlow flow, string? token, string? returnTo, bool chooseAccount)
    {
        var properties = new AuthenticationProperties { Items = { [FlowKey] = flow.ToString() } };
        if (flow != GoogleFlow.Login) properties.Items[TokenKey] = token;
        // Room for the AI assistant approval page, whose address holds the assistant's registration. A longer one would
        // make Google's address back too long for nginx (8 KB): then sign in and open the home page.
        else if (returnTo is { Length: <= MaxReturnTo }) properties.Items[ReturnToKey] = returnTo;
        if (chooseAccount || flow != GoogleFlow.Login) properties.Items[ChooseAccountKey] = "1";
        return properties;
    }

    private static async Task CompleteAsync(TicketReceivedContext ctx)
    {
        var http = ctx.HttpContext;
        var ct = http.RequestAborted;
        ctx.HandleResponse();
        try
        {
            var google = Identity(ctx.Principal!);
            var service = http.RequestServices.GetRequiredService<GoogleSignInService>();
            var token = ctx.Properties!.GetString(TokenKey) ?? "";
            var user = Flow(ctx.Properties) switch
            {
                GoogleFlow.Invite => await service.AcceptInviteAsync(token, google, ct),
                GoogleFlow.Connect => await service.ConnectAsync(token, google, ct),
                _ => await service.SignInAsync(google, ct),
            };
            var auth = http.RequestServices.GetRequiredService<AuthService>();
            // Changed or disabled just now: looking the Google account up again says which.
            var signedIn = await auth.StartSessionAsync(user, ct)
                ?? await auth.StartSessionAsync(await service.SignInAsync(google, ct), ct)
                ?? throw GoogleSignInService.NotConnected();
            await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, AuthCookie.Principal(signedIn),
                new AuthenticationProperties { IsPersistent = true });
            Return(http, ctx.Properties, null);
        }
        catch (DomainException ex)
        {
            Log(http).LogInformation("Google sign-in refused: {Code}", ex.Code);
            Return(http, ctx.Properties, ex.Code);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // This is a page load, not an API call: an error page of JSON would leave the person stuck.
            Log(http).LogError(ex, "Google sign-in failed");
            Return(http, ctx.Properties, "GOOGLE_FAILED");
        }
    }

    private static GoogleIdentity Identity(ClaimsPrincipal principal)
    {
        var subject = principal.FindFirstValue("sub");
        if (string.IsNullOrEmpty(subject))
            throw new InvalidOperationException("Google's ID token has no subject.");
        return new GoogleIdentity(subject, principal.FindFirstValue("email") ?? "",
            bool.TryParse(principal.FindFirstValue("email_verified"), out var verified) && verified, principal.FindFirstValue("name"));
    }

    private static GoogleFlow Flow(AuthenticationProperties? properties) =>
        Enum.TryParse<GoogleFlow>(properties?.GetString(FlowKey), out var flow) ? flow : GoogleFlow.Login;

    /// <summary>
    /// Back into the app, always under APP_URL whatever returnTo says, so this can't redirect to another site.
    /// A refused link keeps its token, after '#' where servers don't see it, so choosing another account just works.
    /// </summary>
    private static void Return(HttpContext http, AuthenticationProperties? properties, string? error)
    {
        var flow = Flow(properties);
        var returnTo = properties?.GetString(ReturnToKey);
        var path = (flow, error) switch
        {
            (GoogleFlow.Login, null) => returnTo ?? "/",
            (_, null) => "/",
            (GoogleFlow.Invite, _) => $"/invite?error={error}#{properties!.GetString(TokenKey)}",
            (GoogleFlow.Connect, _) => $"/connect-account?error={error}#{properties!.GetString(TokenKey)}",
            _ => $"/login?error={error}" + (returnTo is null ? "" : $"&redirect={Uri.EscapeDataString(returnTo)}"),
        };
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Redirect(new Uri(http.RequestServices.GetRequiredService<AppLinks>().Absolute(path)).AbsoluteUri);
    }

    private static ILogger Log(HttpContext http) =>
        http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("MarketingKanban.GoogleSignIn");
}
