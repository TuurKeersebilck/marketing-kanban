namespace MarketingKanban.Application.Auth;

/// <summary>How people prove who they are. One per installation, never both at once (#200).</summary>
public enum SignInMethod
{
    Password,
    Google,
}

/// <summary>
/// The installation's sign-in method, from the environment: with Google's client id and secret set it is Google
/// only, without them passwords. Not in Settings, because nobody could sign in to repair a broken setup there.
/// </summary>
public sealed record SignInSettings(SignInMethod Method, string? GoogleClientId = null, string? GoogleClientSecret = null)
{
    public bool IsGoogle => Method == SignInMethod.Google;

    /// <summary>Half a setup stops the start: falling back to passwords would hide the mistake.</summary>
    public static SignInSettings From(string? googleClientId, string? googleClientSecret)
    {
        var id = string.IsNullOrWhiteSpace(googleClientId) ? null : googleClientId.Trim();
        var secret = string.IsNullOrWhiteSpace(googleClientSecret) ? null : googleClientSecret.Trim();
        return (id, secret) switch
        {
            (null, null) => new(SignInMethod.Password),
            (null, _) => throw new InvalidOperationException("GOOGLE_CLIENT_SECRET is set but GOOGLE_CLIENT_ID is not. Set both to sign in with Google, or neither to use passwords."),
            (_, null) => throw new InvalidOperationException("GOOGLE_CLIENT_ID is set but GOOGLE_CLIENT_SECRET is not. Set both to sign in with Google, or neither to use passwords."),
            _ => new(SignInMethod.Google, id, secret),
        };
    }

    /// <summary>The generated text would print the secret, for example in a log line.</summary>
    public override string ToString() => $"SignInSettings {{ Method = {Method} }}";
}
