using System.Text.Json;
using System.Text.Json.Serialization;
using MarketingKanban.Domain.Exceptions;

namespace MarketingKanban.Application.Imports;

/// <summary>
/// What we read of a Trello board's "Export as JSON" (#255), checked against a real export. Everything can be missing: it is a
/// file someone uploads. <see cref="ReadAsync"/> gives one without empty or double entries, in Trello's order.
/// </summary>
public sealed record TrelloExport(
    string? Name, List<TrelloList>? Lists, List<TrelloCard>? Cards, List<TrelloLabel>? Labels, List<TrelloMember>? Members,
    List<TrelloChecklist>? Checklists, List<TrelloAction>? Actions)
{
    /// <summary>As large as any other file here, and what nginx lets through (client_max_body_size). Trello's own 188-card roadmap is 2.4 MB.</summary>
    public const long MaxBytes = 25 * 1024 * 1024;

    public const int MaxCards = 10_000;
    public const int MaxLists = 500;

    /// <summary>Trello exports only a board's latest actions, and comments are actions: with this many, older ones can be missing.</summary>
    public const int ActionLimit = 1000;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        Converters = { new ReadableText() },
    };

    public static async Task<TrelloExport> ReadAsync(Stream json, CancellationToken ct)
    {
        TrelloExport? export;
        try
        {
            export = await JsonSerializer.DeserializeAsync<TrelloExport>(json, Options, ct);
        }
        catch (JsonException)
        {
            throw NotTrello();
        }
        if (export is not { Name: not null, Lists: not null, Cards: not null })
            throw NotTrello();

        export = export with
        {
            Lists = Clean(export.Lists, l => l.Id).OrderBy(l => l.Pos).ToList(),
            Cards = Clean(export.Cards, c => c.Id).OrderBy(c => c.Pos).ToList(),
            Labels = Clean(export.Labels, l => l.Id),
            // Who left the board isn't among its members, only behind their comments.
            Members = Clean([.. export.Members ?? [], .. (export.Actions ?? []).Where(a => a is { IsComment: true, MemberCreator: not null }).Select(a => a.MemberCreator!)], m => m.Id),
            Checklists = Clean(export.Checklists, c => c.Id).OrderBy(c => c.Pos).ToList(),
            Actions = Clean(export.Actions, a => a.Id),
        };
        if (export.Cards.Count > MaxCards || export.Lists.Count(l => l.Closed != true) > MaxLists)
            throw new ValidationException("IMPORT_TOO_LARGE",
                $"This board is too large to import: at most {MaxCards:N0} cards and {MaxLists} lists.");
        return export;
    }

    private static List<T> Clean<T>(List<T>? items, Func<T, string?> id) where T : class =>
        (items ?? []).Where(i => i is not null && !string.IsNullOrEmpty(id(i))).DistinctBy(id).ToList();

    /// <summary>Without characters that can't be shown: the database refuses a text with a NUL in it.</summary>
    private sealed class ReadableText : JsonConverter<string>
    {
        private static bool IsReadable(char c) => !char.IsControl(c) || c is '\n' or '\r' or '\t';

        public override string? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.GetString() is { } text && !text.All(IsReadable) ? new string([.. text.Where(IsReadable)]) : reader.GetString();

        public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
    }

    private static ValidationException NotTrello() => new("IMPORT_NOT_TRELLO",
        "This isn't an export of a Trello board. In Trello, open the board's menu, choose Print, export and share, and then Export as JSON.");
}

public sealed record TrelloList(string Id, string? Name, bool? Closed, double? Pos);

public sealed record TrelloCard(
    string Id, string? Name, string? Desc, bool? Closed, double? Pos, int? IdShort, string? IdList, string? Due, bool? DueComplete, bool? IsTemplate,
    List<string?>? IdLabels, List<string?>? IdMembers, List<TrelloAttachment?>? Attachments, List<JsonElement>? CustomFieldItems);

public sealed record TrelloLabel(string Id, string? Name, string? Color);

public sealed record TrelloMember(string Id, string? FullName, string? Username);

public sealed record TrelloChecklist(string Id, string? Name, string? IdCard, double? Pos, List<TrelloCheckItem?>? CheckItems);

public sealed record TrelloCheckItem(string? Name, string? State, double? Pos);

public sealed record TrelloAttachment(string? Name, string? Url, bool? IsUpload);

/// <summary>Something that happened on the board; the comments are among them.</summary>
public sealed record TrelloAction(string Id, string? Type, string? Date, string? IdMemberCreator, TrelloMember? MemberCreator, TrelloActionData? Data)
{
    /// <summary>The second is a comment that came along when its card was copied.</summary>
    public bool IsComment => Type is "commentCard" or "copyCommentCard" && Data?.Card?.Id is not null && !string.IsNullOrWhiteSpace(Data.Text);
}

public sealed record TrelloActionData(string? Text, TrelloCardRef? Card);

public sealed record TrelloCardRef(string? Id);
