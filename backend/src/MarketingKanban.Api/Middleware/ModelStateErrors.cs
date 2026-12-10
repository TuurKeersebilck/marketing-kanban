using MarketingKanban.Api.Contracts;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace MarketingKanban.Api.Middleware;

/// <summary>
/// Converts model-binding failures into an <see cref="ErrorResponse"/> without leaking framework
/// text (CLR type names, JSON line numbers) and with keys the frontend can map onto form fields.
/// </summary>
public static class ModelStateErrors
{
    public const string Code = "VALIDATION_FAILED";
    public const string BodyKey = "body";
    private const string InvalidValue = "Invalid value.";

    public static ErrorResponse ToErrorResponse(ModelStateDictionary modelState)
    {
        var errors = new Dictionary<string, string[]>();
        foreach (var (rawKey, entry) in modelState)
        {
            if (entry.Errors.Count == 0)
                continue;

            var key = NormalizeKey(rawKey);
            // Keys starting with '$' come from System.Text.Json: their messages describe CLR types and
            // positions. Errors carrying an exception are framework failures. Both get a generic message;
            // only validation-attribute messages (written by us) pass through.
            var fromJson = rawKey.StartsWith('$');
            var messages = entry.Errors
                .Select(e => fromJson || e.Exception is not null || string.IsNullOrWhiteSpace(e.ErrorMessage)
                    ? InvalidValue
                    : e.ErrorMessage)
                .Distinct();

            errors[key] = errors.TryGetValue(key, out var existing) ? existing.Union(messages).ToArray() : messages.ToArray();
        }

        return new ErrorResponse(Code, "One or more fields are invalid.", errors);
    }

    /// <summary>"$.title" → "title", "$.links[0].Url" → "links[0].url", "$" or "" (the body itself) → "body".</summary>
    internal static string NormalizeKey(string rawKey)
    {
        var key = rawKey.TrimStart('$').TrimStart('.');
        if (key.Length == 0)
            return BodyKey;

        return string.Join('.', key.Split('.').Select(segment =>
            segment.Length == 0 ? segment : char.ToLowerInvariant(segment[0]) + segment[1..]));
    }
}
