using System.ComponentModel;
using System.Globalization;

namespace DotBlaze;

/// <summary>
/// One configuration file of the application, like a file in Laravel's <c>config</c> folder. Subclasses in the
/// application assembly (by convention in <c>config/*.cs</c>) are discovered automatically:
/// <code>
/// public class AppConfig : ConfigFile
/// {
///     public override object Values() => new
///     {
///         name = Env("APP_NAME", "Blog"),
///         debug = Env("APP_DEBUG", IsDevelopment),
///     };
/// }
/// </code>
/// The values are flattened under <see cref="Section"/>, so the example is read as <c>Config.Get("app.name")</c>.
/// Configuration is loaded before the service container exists, so there is no dependency injection here.
/// </summary>
public abstract class ConfigFile
{
    IHostEnvironment? environment;

    /// <summary>
    /// The first segment of every key. Defaults to the class name without the <c>Config</c> suffix, in snake case:
    /// <c>AppConfig</c> → <c>app</c>, <c>MyServicesConfig</c> → <c>my_services</c>.
    /// </summary>
    public virtual string Section => DefaultSection(GetType());

    /// <summary>
    /// The values of this section: an anonymous object, a dictionary, or any object that serializes to JSON.
    /// Nested objects and dictionaries add key segments, arrays add indexes, and <c>null</c> values are left out.
    /// </summary>
    public abstract object Values();

    /// <summary>The resolved host environment (from APP_ENV, falling back to ASP.NET Core), e.g. Development or Production.</summary>
    protected string EnvironmentName => Host.EnvironmentName;

    protected bool IsDevelopment => Host.IsDevelopment();
    protected bool IsProduction => Host.IsProduction();

    /// <summary>Whether the environment is one of the given names (case-insensitive).</summary>
    protected bool IsEnvironment(params string[] names) => names.Any(Host.IsEnvironment);

    /// <summary>A path inside the application root.</summary>
    protected string BasePath(string path = "") => Path.Combine(Host.ContentRootPath, path);

    /// <summary>The environment variable (including those from <c>.env</c>), or <c>null</c> when it is missing or empty.</summary>
    protected static string? Env(string name)
    {
        ConfigLoader.ReadVariables.TryAdd(name, 0);
        return System.Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;
    }

    /// <summary>
    /// The environment variable converted to <typeparamref name="T"/>, or <paramref name="fallback"/> when it is
    /// missing or empty. Booleans also accept <c>1</c>/<c>0</c>, <c>yes</c>/<c>no</c>, and <c>on</c>/<c>off</c>.
    /// </summary>
    protected static T Env<T>(string name, T fallback)
    {
        if (Env(name) is not { } value) return fallback;
        var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        try
        {
            if (type == typeof(bool)) return (T)(object)ParseBool(value);
            if (type == typeof(string)) return (T)(object)value;
            return (T)TypeDescriptor.GetConverter(type).ConvertFromString(null, CultureInfo.InvariantCulture, value)!;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or ArgumentException or InvalidCastException)
        {
            throw new InvalidOperationException($"Environment variable {name}=\"{value}\" is not a valid {type.Name}.", e);
        }
    }

    static bool ParseBool(string value) => value.Trim().ToLowerInvariant() switch
    {
        "true" or "1" or "yes" or "on" => true,
        "false" or "0" or "no" or "off" => false,
        _ => throw new FormatException(),
    };

    IHostEnvironment Host => environment
        ?? throw new InvalidOperationException("The environment is available only while DotBlaze loads the configuration.");

    internal IEnumerable<KeyValuePair<string, string?>> Load(IHostEnvironment env)
    {
        environment = env;
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        ConfigValues.Flatten(Section, Values(), values);
        return values;
    }

    internal static string DefaultSection(Type type)
    {
        var name = type.Name;
        if (name.Length > "Config".Length && name.EndsWith("Config", StringComparison.Ordinal)) name = name[..^"Config".Length];
        return Naming.Snake(name);
    }
}
