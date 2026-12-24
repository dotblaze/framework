namespace DotBlaze;

/// <summary>
/// A DotBlaze package that adds services when the configuration uses it (e.g. DotBlaze.Redis for "driver": "redis").
/// Found by its assembly name, so installing the package is enough.
/// </summary>
public interface IDotBlazePackage
{
    void Register(IServiceCollection services, IConfiguration config);
}

/// <summary>Registered by a package that connects SignalR servers (a backplane), so broadcasting works from any process.</summary>
public sealed class BroadcastBackplane;

internal static class Packages
{
    /// <summary>
    /// Load DotBlaze.Redis when a setting names the redis driver. Queue connections and cache stores are only listed in
    /// config, so without the package they fail when used; sessions, the key store, and broadcasting fail at startup instead
    /// (silently falling back would log users out or lose broadcasts).
    /// </summary>
    public static void Register(IServiceCollection services, IConfiguration config)
    {
        // Only listed drivers too: without the package, the sqs connection or ses mailer fails when it is used.
        if (config.GetSection("queue:connections").GetChildren().Any(c => (c["driver"] ?? c.Key) == "sqs")
            || config.GetSection("mail:mailers").GetChildren().Any(m => (m["transport"] ?? m.Key) == "ses") || config["mail:default"] == "ses")
            Load("DotBlaze.Aws")?.Register(services, config);

        static bool Redis(string? value) => value == "redis";
        var required = Redis(config["app:keys_driver"]) || Redis(config["broadcasting:driver"]) || Redis(config["session:driver"]);
        var listed = config.GetSection("queue:connections").GetChildren().Any(c => Redis(c["driver"]))
                     || config.GetSection("cache:stores").GetChildren().Any(c => Redis(c["driver"]));
        if (!required && !listed) return;

        var package = Load("DotBlaze.Redis");
        if (package is not null) package.Register(services, config);
        else if (required) throw new InvalidOperationException("The 'redis' driver requires package DotBlaze.Redis. Run: dotnet add package DotBlaze.Redis");
    }

    static IDotBlazePackage? Load(string package)
    {
        Assembly assembly;
        try { assembly = Assembly.Load(new AssemblyName(package)); }
        catch (FileNotFoundException) { return null; }
        var type = assembly.GetTypes().Single(t => typeof(IDotBlazePackage).IsAssignableFrom(t) && !t.IsAbstract);
        return (IDotBlazePackage)Activator.CreateInstance(type)!;
    }
}
