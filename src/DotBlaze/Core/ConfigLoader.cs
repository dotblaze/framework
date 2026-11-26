using System.Text.RegularExpressions;

namespace DotBlaze;

/// <summary>
/// Loads config/*.json using the file name as prefix (config/app.json → key app:*),
/// and replaces ${NAME} with environment variables (including those from .env).
/// </summary>
internal static partial class ConfigLoader
{
    public static Dictionary<string, string?> Load(string directory)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(directory)) return result;

        foreach (var file in Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal))
        {
            var prefix = Path.GetFileNameWithoutExtension(file);
            var values = new ConfigurationBuilder().AddJsonFile(file, optional: false).Build().AsEnumerable();
            foreach (var (key, value) in values)
                if (value is not null) result[$"{prefix}:{key}"] = Expand(value);
        }
        return result;
    }

    // Missing variables become an empty string (unlike Laravel's env(), which returns null).
    internal static string Expand(string value) =>
        EnvPlaceholder().Replace(value, m => Environment.GetEnvironmentVariable(m.Groups[1].Value) ?? "");

    [GeneratedRegex(@"\$\{(\w+)\}")]
    private static partial Regex EnvPlaceholder();
}

/// <summary>Loads a .env file into environment variables. Existing variables are not overwritten.</summary>
internal static class DotEnv
{
    public static void Load(string path)
    {
        if (!File.Exists(path)) return;

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var eq = line.IndexOf('=');
            if (eq <= 0) continue;

            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' || value[0] == '\'') && value[^1] == value[0])
                value = value[1..^1];

            if (Environment.GetEnvironmentVariable(key) is null)
                Environment.SetEnvironmentVariable(key, value);
        }
    }
}
