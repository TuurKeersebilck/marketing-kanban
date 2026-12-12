using MarketingKanban.Api.Configuration;

namespace MarketingKanban.Tests.Api;

public class DotEnvTests
{
    [Fact]
    public void Parses_keys_values_comments_quotes_and_export()
    {
        var parsed = DotEnv.Parse([
            "# comment",
            "",
            "PLAIN=value",
            "  SPACED = padded  ",
            "CONNECTION_STRING=Host=db;Password=a=b",
            "DOUBLE=\"quoted value\"",
            "SINGLE='single'",
            "export EXPORTED=yes",
            "COMMENTED=false # skip migrations",
            "HASH_IN_VALUE=abc#def",
            "QUOTED_HASH=\"keep # this\"",
            "NO_EQUALS_SIGN",
            "=no-key",
        ]).ToDictionary(p => p.Key, p => p.Value);

        Assert.Equal("value", parsed["PLAIN"]);
        Assert.Equal("padded", parsed["SPACED"]);
        Assert.Equal("Host=db;Password=a=b", parsed["CONNECTION_STRING"]);
        Assert.Equal("quoted value", parsed["DOUBLE"]);
        Assert.Equal("single", parsed["SINGLE"]);
        Assert.Equal("yes", parsed["EXPORTED"]);
        Assert.Equal("false", parsed["COMMENTED"]);
        Assert.Equal("abc#def", parsed["HASH_IN_VALUE"]);
        Assert.Equal("keep # this", parsed["QUOTED_HASH"]);
        Assert.Equal(9, parsed.Count);
    }

    [Fact]
    public void Load_never_overrides_an_existing_environment_variable()
    {
        var key = $"MK_TEST_{Guid.NewGuid():N}";
        var path = Path.GetTempFileName();
        try
        {
            Environment.SetEnvironmentVariable(key, "from-environment");
            File.WriteAllText(path, $"{key}=from-file");

            DotEnv.Load(path);

            Assert.Equal("from-environment", Environment.GetEnvironmentVariable(key));
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, null);
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_fills_a_variable_that_is_set_but_empty()
    {
        var key = $"MK_TEST_{Guid.NewGuid():N}";
        var path = Path.GetTempFileName();
        try
        {
            Environment.SetEnvironmentVariable(key, "");
            File.WriteAllText(path, $"{key}=from-file");

            DotEnv.Load(path);

            Assert.Equal("from-file", Environment.GetEnvironmentVariable(key));
        }
        finally
        {
            Environment.SetEnvironmentVariable(key, null);
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_ignores_a_missing_file()
    {
        DotEnv.Load(Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.env"));
    }
}
