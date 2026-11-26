namespace DotBlaze;

/// <summary>
/// Laravel-style service provider. Subclasses in the application assembly are discovered automatically.
/// (It is not named ServiceProvider to avoid clashing with Microsoft.Extensions.DependencyInjection.ServiceProvider.)
/// </summary>
public abstract class Provider
{
    public virtual void Register(IServiceCollection services, IConfiguration config) { }
    public virtual void Boot(WebApplication app) { }

    /// <summary>
    /// Default configuration values (for packages), like Laravel's <c>mergeConfigFrom</c>: the application's own
    /// <c>config/*.json</c>, environment variables, and arguments still win. Call it from <see cref="Register"/>:
    /// <c>MergeConfig(config, "courier", new { channel = "mail", retries = 3 })</c>.
    /// </summary>
    protected static void MergeConfig(IConfiguration config, string section, object defaults)
    {
        if (config is not IConfigurationBuilder builder)
            throw new InvalidOperationException("MergeConfig needs the configuration given to Register.");
        var values = new Dictionary<string, string?>();
        Flatten(section, System.Text.Json.JsonSerializer.SerializeToElement(defaults), values);
        builder.Sources.Insert(0, new Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource { InitialData = values });
    }

    static void Flatten(string prefix, System.Text.Json.JsonElement element, Dictionary<string, string?> values)
    {
        switch (element.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Flatten($"{prefix}:{property.Name}", property.Value, values);
                break;
            case System.Text.Json.JsonValueKind.Array:
                var i = 0;
                foreach (var item in element.EnumerateArray()) Flatten($"{prefix}:{i++}", item, values);
                break;
            case System.Text.Json.JsonValueKind.Null:
                break;
            default:
                values[prefix] = element.ValueKind == System.Text.Json.JsonValueKind.String ? element.GetString() : element.GetRawText();
                break;
        }
    }
}
