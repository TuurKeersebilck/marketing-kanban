using System.Text.Json;
using MarketingKanban.Licences;

namespace MarketingKanban.Tests.Licences;

/// <summary>#241: licences.txt in the backend image, and what makes that build fail.</summary>
public sealed class LicenceListTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("licences-");
    private readonly Dictionary<string, object> _targets = [], _libraries = [];

    public void Dispose() => _root.Delete(recursive: true);

    private void Add(string name, string? metadata = "<license type=\"expression\">MIT</license>", string? notice = null, string type = "package", bool shipped = true,
        string noticeFile = "THIRD-PARTY-NOTICES.TXT")
    {
        var path = $"{name.ToLowerInvariant()}/1.0.0";
        _targets[$"{name}/1.0.0"] = shipped ? new { runtime = new Dictionary<string, object> { [$"lib/{name}.dll"] = new { } } } : new { };
        _libraries[$"{name}/1.0.0"] = new { type, path };
        var folder = _root.CreateSubdirectory(path).FullName;
        File.WriteAllText(Path.Combine(folder, "x.nuspec"),
            $"<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>{name}</id><authors>Ann,Bob</authors>{metadata}</metadata></package>");
        if (notice is not null)
            File.WriteAllText(Path.Combine(folder, noticeFile), notice);
    }

    private string Make()
    {
        var deps = Path.Combine(_root.FullName, "app.deps.json");
        File.WriteAllText(deps, JsonSerializer.Serialize(new { targets = new { net = _targets }, libraries = _libraries }));
        return LicenceList.Of(deps, _root.FullName);
    }

    [Fact]
    public void Says_whose_package_it_is_and_gives_each_text_once()
    {
        Add("Beta", "<license type=\"expression\">MIT</license><copyright>Copyright Beta</copyright>", "Contains Gamma.\r\n");
        Add("Alpha", notice: "Contains Gamma.\n");
        Add("Apache", "<license type=\"expression\">Apache-2.0</license>");
        Add("OnlyForBuilding", metadata: null, shipped: false);
        Add("OurOwn", metadata: null, type: "project");

        var text = Make();

        Assert.Contains("\nAlpha 1.0.0: by Ann,Bob\nBeta 1.0.0: Copyright Beta\n\nMIT License\n\nPermission is hereby granted", text);
        Assert.Contains("\nApache 1.0.0: by Ann,Bob\n\n", text);
        Assert.Contains("TERMS AND CONDITIONS FOR USE, REPRODUCTION, AND DISTRIBUTION", text);
        Assert.Contains("Notices that come with\nAlpha 1.0.0\nBeta 1.0.0\n", text);
        Assert.Equal(2, text.Split("Contains Gamma.").Length);
        Assert.Equal(2, text.Split("Permission is hereby granted").Length);
        Assert.DoesNotContain("OnlyForBuilding", text);
        Assert.DoesNotContain("OurOwn", text);
    }

    [Fact]
    public void Fails_with_every_package_without_a_licence_or_with_one_we_dont_accept()
    {
        Add("Fine");
        Add("Silent", metadata: null);
        Add("Copyleft", "<license type=\"expression\">AGPL-3.0-only</license>");
        Add("Elsewhere", "<licenseUrl>https://example.test/licence</licenseUrl>");

        var error = Assert.Throws<LicenceException>(Make);

        Assert.Equal("""
            These packages end up in the backend (backend/tools/MarketingKanban.Licences):
            - Copyleft 1.0.0: its licence (AGPL-3.0-only) isn't one we accept
            - Elsewhere 1.0.0: its licence (https://example.test/licence) isn't one we accept
            - Silent 1.0.0: it doesn't say which licence it has
            """, error.Message, ignoreLineEndingDifferences: true);
    }

    [Theory]
    [InlineData("THIRD_PARTY_NOTICES.md", true)]
    [InlineData("ThirdPartyNotices.txt", true)]
    [InlineData("LICENSE-MIT", true)]
    [InlineData("LICENSE.txt", true)]
    [InlineData("license.targets", false)]
    [InlineData("README.md", false)]
    public void Takes_along_what_the_package_says_about_licences(string file, bool taken)
    {
        Add("Alpha", notice: "Contains Gamma.", noticeFile: file);
        Assert.Equal(taken, Make().Contains("Contains Gamma."));
    }

    /// <summary>The text we have for this licence has Npgsql's name in it.</summary>
    [Fact]
    public void Doesnt_give_Npgsqls_licence_to_someone_else()
    {
        const string licence = "<license type=\"expression\">PostgreSQL</license>";
        Add("Npgsql.Extra", licence);
        Assert.Contains("Copyright (c) 2002-2025, Npgsql", Make());
        Add("Another", licence);
        Assert.Contains("- Another 1.0.0: we only have the text of its licence (PostgreSQL) as Npgsql has it", Assert.Throws<LicenceException>(Make).Message);
    }

    /// <summary>So a package with another licence is seen here, and not only when the image is built for a release.</summary>
    [Fact]
    public void The_packages_we_use_now_have_a_licence_we_accept()
    {
        var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } folder ? folder : LicenceList.DefaultPackages;
        var text = LicenceList.Of(Path.Combine(AppContext.BaseDirectory, "MarketingKanban.Api.deps.json"), packages);
        Assert.Contains("\nNpgsql ", text);
        Assert.Contains("\nSerilog ", text);
    }
}
