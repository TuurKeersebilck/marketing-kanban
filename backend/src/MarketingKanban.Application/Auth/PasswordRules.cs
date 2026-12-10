using MarketingKanban.Domain.Exceptions;

namespace MarketingKanban.Application.Auth;

public static class PasswordRules
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    /// <summary>Length only (security#Authentication): long passphrases beat composition rules.</summary>
    public static void Validate(string password, string field = "password")
    {
        if (password.Length < MinLength || password.Length > MaxLength)
            throw new ValidationException("VALIDATION_FAILED", "Some fields are invalid.",
                new Dictionary<string, string[]> { [field] = [$"Use {MinLength} to {MaxLength} characters."] });
    }

    /// <summary>The form Identity compares emails and user names in.</summary>
    public static string Normalize(string email) => email.Trim().ToUpperInvariant();
}
