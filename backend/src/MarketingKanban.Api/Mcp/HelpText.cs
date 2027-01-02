using System.Text.Json;
using MarketingKanban.Domain.Authorization;

namespace MarketingKanban.Api.Mcp;

public sealed record HelpTopic(string Topic, string Title, string Summary, string Text)
{
    /// <summary>The headings in the text, so an assistant can see from the list which topic explains something (#283).</summary>
    public IReadOnlyList<string> Sections { get; } =
        Text.Split('\n').Where(line => line.StartsWith("## ", StringComparison.Ordinal)).Select(line => line[3..]).ToList();
}
public sealed record HelpPermission(string Label, string WhoCan);

/// <summary>
/// The text of the app's help pages, for AI assistants (#179). help.json is made from those pages by the
/// frontend test assistantHelp.spec.ts, which fails when they differ. Don't edit it by hand.
/// </summary>
public static class HelpText
{
    private sealed record Content(IReadOnlyList<HelpTopic> Topics, IReadOnlyDictionary<Permission, HelpPermission> Permissions);

    private static readonly Lazy<Content> Loaded = new(() =>
    {
        using var stream = typeof(HelpText).Assembly.GetManifestResourceStream("help.json")!;
        return JsonSerializer.Deserialize<Content>(stream, JsonSerializerOptions.Web)!;
    });

    public static IReadOnlyList<HelpTopic> Topics => Loaded.Value.Topics;
    public static IReadOnlyDictionary<Permission, HelpPermission> Permissions => Loaded.Value.Permissions;
}
