namespace MarketingKanban.Application.Auth;

/// <summary>
/// How people prove who they are, from the environment. Email and password always work; with Google's client id and
/// secret set, Google is there too (#200, #214), so people without a Google account still get in. Not in Settings,
/// because nobody could sign in to repair a broken setup there.
/// </summary>
public sealed record SignInSettings(string? GoogleClientId = null, string? GoogleClientSecret = null)
{
    public bool HasGoogle => GoogleClientId is not null;

    /// <summary>Half a setup stops the start: leaving the button away would hide the mistake.</summary>
    public static SignInSettings From(string? googleClientId, string? googleClientSecret)
    {
        var id = string.IsNullOrWhiteSpace(googleClientId) ? null : googleClientId.Trim();
        var secret = string.IsNullOrWhiteSpace(googleClientSecret) ? null : googleClientSecret.Trim();
        return (id, secret) switch
        {
            (null, not null) => throw new InvalidOperationException("GOOGLE_CLIENT_SECRET is set but GOOGLE_CLIENT_ID is not. Set both to offer Google next to passwords, or neither for passwords only."),
            (not null, null) => throw new InvalidOperationException("GOOGLE_CLIENT_ID is set but GOOGLE_CLIENT_SECRET is not. Set both to offer Google next to passwords, or neither for passwords only."),
            _ => new(id, secret),
        };
    }

    /// <summary>The generated text would print the secret, for example in a log line.</summary>
    public override string ToString() => $"SignInSettings {{ HasGoogle = {HasGoogle} }}";
}
