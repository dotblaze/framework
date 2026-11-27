namespace DotBlazeApp.Configuration;

public class QueueConfig : ConfigFile
{
    public override object Values() => new
    {
        @default = "database",
        worker = false,
        connections = new
        {
            sync = new { driver = "sync" },
            database = new { driver = "database", queue = "default", retry_after = 90 },
            redis = new { driver = "redis", connection = "default", queue = "default", retry_after = 90 },
        },
        manager = new
        {
            supervisors = new Dictionary<string, object>
            {
                ["supervisor-1"] = new
                {
                    queue = new[] { "default" },
                    balance = "auto",
                    auto_scaling_strategy = "time",
                    min_processes = 1,
                    max_processes = 3,
                    balance_max_shift = 1,
                    balance_cooldown = 3,
                    memory = 512,
                    tries = 1,
                    timeout = 60,
                    nice = 0,
                },
            },
            environments = new
            {
                production = new Dictionary<string, object>
                {
                    ["supervisor-1"] = new { max_processes = 10 },
                },
                local = new Dictionary<string, object>
                {
                    ["supervisor-1"] = new { max_processes = 3 },
                },
            },
        },
    };
}
