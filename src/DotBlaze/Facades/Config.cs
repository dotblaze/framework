namespace DotBlaze;

/// <summary>Access config with dot notation: <c>Config.Get&lt;string&gt;("app.name")</c>.</summary>
public static class Config
{
    static IConfiguration Source => Facade.Resolve<IConfiguration>();
    static string Key(string key) => key.Replace('.', ':');

    public static T? Get<T>(string key) => Source.GetValue<T>(Key(key));
    public static T Get<T>(string key, T fallback) => Source.GetValue(Key(key), fallback)!;

    // Applies to the whole application (like Laravel's runtime config()), not just this request.
    public static void Set(string key, string? value) => Source[Key(key)] = value;
}
