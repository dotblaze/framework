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
    /// Register embedded resources for vendor:publish in Register; keys are manifest resource names, values are
    /// application-relative destinations. UTF-8 resources ending in .stub replace {{RootNamespace}}; other files are copied unchanged.
    /// </summary>
    protected void Publishes(IServiceCollection services, IReadOnlyDictionary<string, string> resources, params string[] tags)
    {
        foreach (var (resource, destination) in resources)
            services.AddSingleton(new PublishableResource(GetType(), resource, destination, [.. tags]));
    }

    /// <summary>
    /// Default configuration values (for packages), like Laravel's <c>mergeConfigFrom</c>: the application's own
    /// <c>config/*.cs</c>, environment variables, and arguments still win. Call it from <see cref="Register"/>:
    /// <c>MergeConfig(config, "courier", new { channel = "mail", retries = 3 })</c>.
    /// </summary>
    protected static void MergeConfig(IConfiguration config, string section, object defaults)
    {
        if (config is not IConfigurationBuilder builder)
            throw new InvalidOperationException("MergeConfig needs the configuration given to Register.");
        var values = new Dictionary<string, string?>();
        ConfigValues.Flatten(section, defaults, values);
        builder.Sources.Insert(0, new Microsoft.Extensions.Configuration.Memory.MemoryConfigurationSource { InitialData = values });
    }
}
