using MarketingKanban.Domain.Exceptions;

namespace MarketingKanban.Application.Abstractions;

/// <summary>
/// Absolute links for emails, from APP_URL (e.g. https://kanban.example.com). Never derived from
/// the request's Host header, which a client controls. Tokens go after '#', which browsers never
/// send to a server, so they don't end up in access logs.
/// </summary>
public sealed class AppLinks(string? appUrl)
{
    private readonly Uri? _base =
        Uri.TryCreate(appUrl?.TrimEnd('/'), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u
            : null;

    public bool IsConfigured => _base is not null;

    /// <summary>The app's origin (scheme, host and port), as browsers send it in an <c>Origin</c> header.</summary>
    public string? Origin => _base?.GetLeftPart(UriPartial.Authority);

    public string Invite(string token) => $"{Base()}/invite#{token}";
    public string ResetPassword(string token) => $"{Base()}/reset-password#{token}";
    public string ConnectAccount(string token) => $"{Base()}/connect-account#{token}";
    public string Home() => $"{Base()}/";
    public string PrivacyNotice() => $"{Base()}/privacy";
    public string Terms() => $"{Base()}/terms";

    /// <summary>An app path such as "/api/workspace/logo?v=2" as an absolute URL.</summary>
    public string Absolute(string path) => $"{Base()}/{path.TrimStart('/')}";

    private string Base() => _base?.ToString().TrimEnd('/')
        ?? throw new ConflictException("APP_URL_NOT_CONFIGURED", "Links can't be sent: set APP_URL on the server.");
}
