using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MarketingKanban.Licences;

public sealed class LicenceException(string message) : Exception(message);

/// <summary>
/// The licences of the NuGet packages in the backend image (#241), as text. A NuGet package only names its licence, its text
/// isn't in the package or the .dll: it is here, in Accepted/, one file per licence we accept. Another one fails the build:
/// read what it asks for before adding its text.
/// </summary>
public static partial class LicenceList
{
    private static readonly string Line = new('=', 80);

    public static string DefaultPackages => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private sealed record Package(string Title, string Copyright, string Licence, IReadOnlyList<string> Notices);

    /// <param name="depsFile">The app's .deps.json: which packages have a file in it.</param>
    /// <param name="packagesFolder">Where NuGet unpacked them.</param>
    /// <exception cref="LicenceException">With everything that is wrong at once.</exception>
    public static string Of(string depsFile, string packagesFolder)
    {
        var texts = AcceptedTexts();
        var problems = new List<string>();
        var packages = new List<Package>();
        foreach (var (title, path) in Shipped(depsFile))
        {
            var folder = Path.Combine(packagesFolder, path);
            var about = XDocument.Load(Directory.GetFiles(folder, "*.nuspec").Single()).Root!.Elements().Single(e => e.Name.LocalName == "metadata");
            string? Read(string name) => about.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } value ? value : null;
            var licence = Read("license") ?? Read("licenseUrl");
            if (licence is null)
                problems.Add($"{title}: it doesn't say which licence it has");
            else if (!texts.ContainsKey(licence))
                problems.Add($"{title}: its licence ({licence}) isn't one we accept");
            else if (licence == "PostgreSQL" && !title.StartsWith("Npgsql", StringComparison.Ordinal))
                problems.Add($"{title}: we only have the text of its licence ({licence}) as Npgsql has it, with their name in it");
            else
                packages.Add(new Package(title, Read("copyright") ?? $"by {Read("authors")}", licence,
                    [.. Directory.GetFiles(folder).Where(f => Notice().IsMatch(Path.GetFileName(f))).Order(StringComparer.Ordinal).Select(Text)]));
        }
        if (problems.Count > 0)
            throw new LicenceException($"These packages end up in the backend (backend/tools/MarketingKanban.Licences):\n- {string.Join("\n- ", problems.Order(StringComparer.Ordinal))}");

        var result = new StringBuilder("The backend contains the work of others, below with the licence of each. The licences of .NET itself are in /usr/share/dotnet.\n");
        void Section(string heading, string text) => result.Append($"\n{Line}\n{heading}\n{Line}\n\n{text}\n");
        foreach (var group in packages.GroupBy(p => p.Licence).OrderBy(g => g.Key, StringComparer.Ordinal))
            Section(group.Key, $"{string.Join('\n', group.Select(p => $"{p.Title}: {p.Copyright}"))}\n\n{texts[group.Key]}");
        // What packages contain from others again: many come with the same file.
        foreach (var group in packages.SelectMany(p => p.Notices, (p, text) => (p.Title, Text: text)).GroupBy(n => n.Text))
            Section($"Notices that come with\n{string.Join('\n', group.Select(n => n.Title))}", group.Key);
        return result.ToString();
    }

    /// <summary>Packages with a file in the app, in order of name. Those that only helped to build it have none.</summary>
    private static List<(string Title, string Path)> Shipped(string depsFile)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(depsFile));
        var libraries = json.RootElement.GetProperty("libraries");
        return json.RootElement.GetProperty("targets").EnumerateObject().SelectMany(t => t.Value.EnumerateObject())
            .Where(p => libraries.GetProperty(p.Name).GetProperty("type").GetString() == "package"
                && new[] { "runtime", "runtimeTargets", "native", "resources" }.Any(kind => p.Value.TryGetProperty(kind, out _)))
            .Select(p => (p.Name.Replace('/', ' '), libraries.GetProperty(p.Name).GetProperty("path").GetString()!))
            .Distinct().OrderBy(p => p.Item1, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static Dictionary<string, string> AcceptedTexts()
    {
        var assembly = typeof(LicenceList).Assembly;
        return assembly.GetManifestResourceNames().ToDictionary(name => name, name =>
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
            return reader.ReadToEnd().ReplaceLineEndings("\n").Trim('\n');
        });
    }

    private static string Text(string file) => File.ReadAllText(file).ReplaceLineEndings("\n").Trim('\n');

    // The same names as in frontend/licences.ts. Not every extension: a license.targets is no text.
    [GeneratedRegex(@"^((licen[cs]e|copying)([-_][\w-]+)?|notice|third[-_]?party[-_]?notices?)(\.(md|txt))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Notice();
}
