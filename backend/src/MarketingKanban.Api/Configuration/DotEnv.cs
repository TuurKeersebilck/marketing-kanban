namespace MarketingKanban.Api.Configuration;

/// <summary>
/// Loads KEY=VALUE pairs from a .env file into the process environment for local development.
/// Variables that are already set win, so Docker and CI environment variables are never overridden.
/// </summary>
public static class DotEnv
{
    public static void Load(string path)
    {
        if (!File.Exists(path))
            return;

        foreach (var (key, value) in Parse(File.ReadAllLines(path)))
        {
            // An empty variable counts as unset: compose files often pass `KEY=${KEY}` through empty.
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
    }

    internal static IEnumerable<(string Key, string Value)> Parse(IEnumerable<string> lines)
    {
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            if (line.StartsWith("export ", StringComparison.Ordinal))
                line = line["export ".Length..].TrimStart();

            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();

            // Values may contain '=' (connection strings, base64) and are only unquoted, never unescaped.
            // Quoted values are taken literally; unquoted values end at an inline " #" comment.
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
            {
                value = value[1..^1];
            }
            else
            {
                var comment = value.IndexOf(" #", StringComparison.Ordinal);
                if (comment >= 0)
                    value = value[..comment].TrimEnd();
            }

            yield return (key, value);
        }
    }
}
