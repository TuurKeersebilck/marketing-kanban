using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace MarketingKanban.Api.Mcp;

/// <summary>What an AI assistant told us about itself when it registered. The name is only its own claim.</summary>
public sealed record McpClient(string Name, IReadOnlyList<string> RedirectUris);

/// <summary>
/// OAuth client registration without storing anything (#156): the client id is the registration itself,
/// encrypted with the app's Data Protection keys. Anyone may register (that is how assistants introduce
/// themselves), so this way it can't fill the database, and the server never fetches a client's address.
/// </summary>
public sealed class McpClients(IDataProtectionProvider protection)
{
    public const int MaxRedirectUris = 5;
    public const int MaxUriLength = 500;
    public const int MaxNameLength = 100;

    private readonly IDataProtector _protector = protection.CreateProtector("mcp-client");

    /// <summary>Null when a redirect address isn't allowed.</summary>
    public string? Register(string? name, IReadOnlyList<string>? redirectUris)
    {
        if (redirectUris is null || redirectUris.Count is 0 or > MaxRedirectUris || !redirectUris.All(IsAllowed))
            return null;
        name = new string((name ?? "").Where(IsVisible).ToArray()).Trim();
        if (name.Length == 0) name = "Unnamed app";
        if (name.Length > MaxNameLength) name = name[..MaxNameLength];
        return _protector.Protect(JsonSerializer.Serialize(new McpClient(name, redirectUris)));
    }

    public McpClient? Read(string? clientId)
    {
        if (string.IsNullOrEmpty(clientId))
            return null;
        try
        {
            return JsonSerializer.Deserialize<McpClient>(_protector.Unprotect(clientId));
        }
        catch (CryptographicException)
        {
            return null; // made up, or from another installation
        }
    }

    /// <summary>
    /// Exactly a registered address. Programs on the user's own computer pick a free port every time, so for
    /// a loopback address the port may differ (RFC 8252 section 7.3).
    /// </summary>
    public static bool Matches(McpClient client, string? redirectUri) =>
        redirectUri is not null && IsAllowed(redirectUri)
        && client.RedirectUris.Any(r => r == redirectUri || (IsLoopback(new Uri(r)) && WithoutPort(r) == WithoutPort(redirectUri)));

    /// <summary>
    /// https anywhere, or http on the user's own computer. Never another scheme (javascript:, custom apps). The user
    /// decides by this address, so it must be written plainly: ASCII only (a Cyrillic letter can look just like a
    /// Latin one; the xn-- form is fine) and starting with exactly the host we show, so that a browser can't read
    /// another host in it than we do.
    /// </summary>
    public static bool IsAllowed(string uri) =>
        uri.Length <= MaxUriLength && Uri.TryCreate(uri, UriKind.Absolute, out var u)
        && u.UserInfo.Length == 0 && u.Fragment.Length == 0 && !uri.Contains('#')
        && uri.All(c => c is > ' ' and <= '~' and not '\\')
        && uri.StartsWith($"{u.Scheme}://{u.Host}", StringComparison.OrdinalIgnoreCase)
        && (uri.Length == $"{u.Scheme}://{u.Host}".Length || uri[$"{u.Scheme}://{u.Host}".Length] is ':' or '/' or '?')
        && (u.Scheme == Uri.UriSchemeHttps || IsLoopback(u));

    /// <summary>Not control characters, nor invisible ones that turn text around or hide in it.</summary>
    private static bool IsVisible(char c) =>
        char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator);

    public static string HostOf(string uri) => new Uri(uri).Host;

    public static bool IsLoopback(Uri u) => u.Scheme == Uri.UriSchemeHttp && u.Host is ("localhost" or "127.0.0.1" or "[::1]");

    private static string WithoutPort(string uri) => new UriBuilder(uri) { Port = -1 }.Uri.AbsoluteUri;
}
