using System.Text.Json.Serialization;

namespace MarketingKanban.Api.Contracts;

/// <summary>
/// The one error shape every endpoint returns. The frontend switches on <see cref="Code"/>,
/// shows <see cref="Message"/>, and maps <see cref="Errors"/> (field → messages) onto form fields.
/// </summary>
public sealed record ErrorResponse(
    string Code,
    string Message,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? Errors = null);
