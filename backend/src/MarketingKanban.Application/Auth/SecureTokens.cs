using System.Security.Cryptography;
using System.Text;

namespace MarketingKanban.Application.Auth;

/// <summary>Tokens for links in emails: 256 random bits, URL-safe, stored only as a SHA-256 hash.</summary>
public static class SecureTokens
{
    public static string Create() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
