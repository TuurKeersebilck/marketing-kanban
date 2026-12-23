using System.Globalization;

namespace MarketingKanban.Api.Configuration;

/// <summary>
/// How many proxies stand in front of the API (TRUSTED_PROXY_HOPS). Each one adds the address it saw to
/// X-Forwarded-For, and the visitor's own address is that many entries from the end. Everything before it was
/// written by the visitor. So one too many lets visitors make up an address and get around the limits per IP
/// (sign-in, email links); one too few gives the address of a proxy, and its visitors share a limit.
/// </summary>
public static class ProxyHops
{
    /// <summary>The reverse proxy on the host and the frontend's nginx, the setup in the README. Too few rather than too many.</summary>
    public const int Default = 2;

    public static int From(string? setting)
    {
        if (string.IsNullOrWhiteSpace(setting))
            return Default;
        if (int.TryParse(setting.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var hops) && hops is >= 1 and <= 10)
            return hops;
        throw new InvalidOperationException("TRUSTED_PROXY_HOPS must be a number from 1 to 10: how many proxies stand in front of the backend, the app's own nginx included.");
    }
}
