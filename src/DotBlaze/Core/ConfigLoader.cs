using System.Collections.Concurrent;
using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// Loads the application's <see cref="ConfigFile"/> classes (config/*.cs): each one's values are flattened under its
/// section (AppConfig → key app:*).
/// </summary>
internal static class ConfigLoader
{
    /// <summary>The environment variables the config classes asked for through <c>Env</c>.</summary>
    internal static readonly ConcurrentDictionary<string, byte> ReadVariables = new(StringComparer.Ordinal);

    /// <summary>The config classes of the application assembly itself (packages use <c>Provider.MergeConfig</c>).</summary>
    public static Dictionary<string, string?> Load(Assembly appAssembly, IHostEnvironment env) =>
        Load(appAssembly.GetTypes().Where(t => t.IsSubclassOf(typeof(ConfigFile)) && !t.IsAbstract), env);

    internal static Dictionary<string, string?> Load(IEnumerable<Type> configTypes, IHostEnvironment env)
    {
        var configDirectory = Path.Combine(env.ContentRootPath, "config");
        if (Directory.Exists(configDirectory) && Directory.GetFiles(configDirectory, "*.json") is { Length: > 0 } json)
            throw new InvalidOperationException(
                $"config/{Path.GetFileName(json.Order(StringComparer.Ordinal).First())} is no longer read: DotBlaze configuration is written in C#. " +
                "Replace each config/*.json file with a class in config/*.cs, e.g. `public class AppConfig : ConfigFile " +
                "{ public override object Values() => new { name = \"Blog\", key = Env(\"APP_KEY\") }; }`, " +
                "and use Env(\"NAME\") instead of ${NAME}. See docs/configuration.md.");

        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var sections = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in configTypes.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            if (type.GetConstructor(Type.EmptyTypes) is null)
                throw new InvalidOperationException($"Config class {type.FullName} needs a public parameterless constructor.");
            var file = (ConfigFile)Activator.CreateInstance(type)!;
            var section = file.Section;
            if (sections.TryGetValue(section, out var other))
                throw new InvalidOperationException($"Config classes {other.FullName} and {type.FullName} both define the section '{section}'.");
            sections[section] = type;
            foreach (var (key, value) in file.Load(env)) result[key] = value;
        }
        return result;
    }
}

/// <summary>Flattens an object (anonymous object, dictionary, POCO) into configuration keys.</summary>
internal static class ConfigValues
{
    public static void Flatten(string section, object values, IDictionary<string, string?> into) =>
        Flatten(section, JsonSerializer.SerializeToElement(values, values.GetType()), into);

    static void Flatten(string prefix, JsonElement element, IDictionary<string, string?> values)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Flatten($"{prefix}:{property.Name}", property.Value, values);
                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in element.EnumerateArray()) Flatten($"{prefix}:{i++}", item, values);
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                break;
            default:
                values[prefix] = element.ValueKind == JsonValueKind.String ? element.GetString() : element.GetRawText();
                break;
        }
    }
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
