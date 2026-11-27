namespace DotBlazeApp.Configuration;

public class CacheConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "memory",
        prefix = "cache:",
        stores = new
        {
            memory = new { driver = "memory" },
            database = new { driver = "database", table = "cache", lock_table = "cache_locks" },
            redis = new { driver = "redis", connection = "cache" },
        },
    };
}
