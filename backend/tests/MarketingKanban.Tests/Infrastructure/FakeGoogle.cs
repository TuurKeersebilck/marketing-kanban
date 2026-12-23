using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Web;
using MarketingKanban.Api.Authorization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace MarketingKanban.Tests.Infrastructure;

/// <summary>
/// Google's side of the sign-in, without the network: it gives out codes and signs real ID tokens with its own key.
/// The app's OpenID Connect handler is the real one, so signature, issuer, audience, expiry, nonce, state and PKCE
/// are really checked.
/// </summary>
public sealed class FakeGoogle : HttpMessageHandler
{
    public const string ClientId = "test-client.apps.googleusercontent.com";
    public const string ClientSecret = "test-secret";
    private const string Issuer = "https://accounts.google.com";

    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "google-1" };
    private readonly Dictionary<string, (string Nonce, string Challenge, string RedirectUri, Person Person)> _codes = [];

    public sealed record Person(string Subject, string Email, bool EmailVerified = true, string? Name = "Ann Peeters");

    // What a test can make Google (or someone pretending to be Google) do wrong.
    public string? NonceOverride { get; set; }
    public string AudienceOverride { get; set; } = ClientId;
    public string IssuerOverride { get; set; } = Issuer;
    public SecurityKey? SigningKeyOverride { get; set; }
    public DateTime Expires { get; set; } = DateTime.UtcNow.AddHours(1);
    public bool Down { get; set; }
    public int TokenRequests { get; private set; }

    public OpenIdConnectConfiguration Configuration
    {
        get
        {
            var c = new OpenIdConnectConfiguration
            {
                Issuer = Issuer,
                AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth",
                TokenEndpoint = "https://oauth2.googleapis.com/token",
            };
            c.SigningKeys.Add(_key);
            return c;
        }
    }

    /// <summary>The person picks an account on Google's page: gives the code and state Google sends back.</summary>
    public (string Code, string State) Approve(string authorizeUrl, Person person)
    {
        var q = HttpUtility.ParseQueryString(new Uri(authorizeUrl).Query);
        Assert.Equal("S256", q["code_challenge_method"]);
        var code = Guid.NewGuid().ToString("N");
        _codes[code] = (q["nonce"]!, q["code_challenge"]!, q["redirect_uri"]!, person);
        return (code, q["state"]!);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        TokenRequests++;
        if (Down) throw new HttpRequestException("Google is down");
        Assert.Equal("https://oauth2.googleapis.com/token", request.RequestUri!.ToString());
        var form = HttpUtility.ParseQueryString(await request.Content!.ReadAsStringAsync(ct));
        var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"] ?? "")));
        if (form["client_secret"] != ClientSecret || !_codes.Remove(form["code"] ?? "", out var issued)
            || issued.Challenge != challenge || issued.RedirectUri != form["redirect_uri"])
            return new HttpResponseMessage(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error = "invalid_grant" }) };

        var claims = new Dictionary<string, object>
        {
            ["sub"] = issued.Person.Subject, ["email"] = issued.Person.Email, ["email_verified"] = issued.Person.EmailVerified,
            ["nonce"] = NonceOverride ?? issued.Nonce,
        };
        if (issued.Person.Name is { } name) claims["name"] = name;
        var idToken = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = IssuerOverride, Audience = AudienceOverride, Claims = claims,
            IssuedAt = Expires.AddHours(-1), NotBefore = Expires.AddHours(-1), Expires = Expires,
            SigningCredentials = new SigningCredentials(SigningKeyOverride ?? _key, SecurityAlgorithms.RsaSha256),
        });
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { access_token = "access", id_token = idToken, token_type = "Bearer", expires_in = 3599 }),
        };
    }
}

/// <summary>The real API, set up for Google sign-in, with <see cref="FakeGoogle"/> on the other side.</summary>
public sealed class GoogleApiFactory(string cs, FakeGoogle google, bool testAuth = false) : ApiFactory(cs)
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("GOOGLE_CLIENT_ID", FakeGoogle.ClientId);
        builder.UseSetting("GOOGLE_CLIENT_SECRET", FakeGoogle.ClientSecret);
        builder.ConfigureServices(s =>
        {
            s.Configure<OpenIdConnectOptions>(GoogleSignIn.Scheme, o =>
            {
                o.Configuration = google.Configuration;
                o.BackchannelHttpHandler = google;
            });
            if (testAuth) s.AddTestAuthentication();
        });
    }
}

/// <summary>One browser going through the flow: keeps cookies like a browser does, and follows nothing by itself.</summary>
public sealed class GoogleBrowser(HttpClient client, FakeGoogle google)
{
    private readonly Dictionary<string, string> _cookies = [];
    public IReadOnlyDictionary<string, string> Cookies => _cookies;
    public List<string> SetCookies { get; } = [];

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        if (_cookies.Count > 0) request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        var response = await client.SendAsync(request);
        if (response.Headers.TryGetValues("Set-Cookie", out var set))
            foreach (var cookie in set)
            {
                SetCookies.Add(cookie);
                var pair = cookie.Split(';')[0].Split('=', 2);
                if (pair[1].Length == 0) _cookies.Remove(pair[0]);
                else _cookies[pair[0]] = pair[1];
            }
        return response;
    }

    public Task<HttpResponseMessage> StartAsync(string flow, string? token = null, string? returnTo = null, bool chooseAccount = false) =>
        SendAsync(HttpMethod.Post, "/api/auth/google", new { flow, token, returnTo, chooseAccount });

    public async Task<string> StartUrlAsync(string flow, string? token = null, string? returnTo = null, bool chooseAccount = false)
    {
        var response = await StartAsync(flow, token, returnTo, chooseAccount);
        var json = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, json);
        return JsonDocument.Parse(json).RootElement.GetProperty("url").GetString()!;
    }

    /// <summary>Google sends the browser back. Gives where the app then sends it, without the origin.</summary>
    public async Task<string> CallbackAsync(string query)
    {
        var response = await SendAsync(HttpMethod.Get, GoogleSignIn.CallbackPath + query);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.StartsWith("https://kanban.example.test/", location);
        return location["https://kanban.example.test".Length..];
    }

    /// <summary>The whole trip: start, choose this account, come back.</summary>
    public async Task<string> GoAsync(string flow, FakeGoogle.Person person, string? token = null, string? returnTo = null)
    {
        var (code, state) = google.Approve(await StartUrlAsync(flow, token, returnTo), person);
        return await CallbackAsync($"?code={code}&state={Uri.EscapeDataString(state)}");
    }

    public Task<HttpResponseMessage> MeAsync() => SendAsync(HttpMethod.Get, "/api/auth/me");
}
