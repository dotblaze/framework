namespace Rakit;

/// <summary>
/// Built-in console commands, run through the app itself: <c>dotnet run -- migrate</c>.
/// </summary>
// shortcut: hand-rolled argument parsing for the built-in commands; Phase 6 moves this to System.CommandLine with make:* and app commands.
internal static class Commands
{
    static readonly (string Name, string Help)[] Known =
    [
        ("list", "List commands"),
        ("migrate", "Run pending migrations"),
        ("migrate:rollback", "Roll back the last migration batch"),
        ("migrate:reset", "Roll back all migrations"),
        ("migrate:fresh", "Drop all tables on the default connection and re-run all migrations"),
        ("migrate:status", "Show which migrations have run"),
        ("db:check", "Compare models with the database schema"),
        ("queue:work", "Process jobs: --queue=a,b --connection=name --sleep=3 --stop-when-empty"),
        ("queue:failed", "List failed jobs"),
        ("queue:retry", "Push failed jobs back onto the queue: queue:retry <id|all>"),
        ("queue:flush", "Delete all failed jobs"),
        ("route:list", "List registered routes"),
    ];

    public static bool IsCommand(string[] args) =>
        args.Length > 0 && Known.Any(k => k.Name == args[0]);

    public static async Task<int> Run(IServiceProvider services, string[] args)
    {
        var name = args[0];
        var options = args.Skip(1).Where(a => a.StartsWith("--")).Select(a => a[2..].Split('=', 2))
            .ToDictionary(p => p[0], p => p.Length > 1 ? p[1] : "true");
        var positional = args.Skip(1).Where(a => !a.StartsWith("--")).ToArray();

        var code = 0;
        await ServiceScope.Run(services, async () => code = await Execute(services, name, options, positional));
        return code;
    }

    static async Task<int> Execute(IServiceProvider root, string name, Dictionary<string, string> options, string[] positional)
    {
        var scope = ServiceScope.Current;
        switch (name)
        {
            case "list":
                foreach (var (command, help) in Known) Console.WriteLine($"  {command,-18} {help}");
                return 0;

            case "migrate":
                Print("Migrated", await scope.GetRequiredService<Migrator>().Migrate());
                return 0;

            case "migrate:rollback":
                Print("Rolled back", await scope.GetRequiredService<Migrator>().Rollback());
                return 0;

            case "migrate:reset":
                Print("Rolled back", await scope.GetRequiredService<Migrator>().Rollback(all: true));
                return 0;

            case "migrate:fresh":
                Print("Migrated", await scope.GetRequiredService<Migrator>().Fresh());
                return 0;

            case "migrate:status":
                foreach (var (migration, batch) in await scope.GetRequiredService<Migrator>().Status())
                    Console.WriteLine($"  {(batch is null ? "Pending" : $"Ran [{batch}]"),-10} {migration}");
                return 0;

            case "db:check":
                var problems = await scope.GetRequiredService<SchemaChecker>().Problems();
                foreach (var problem in problems) Console.WriteLine($"  {problem}");
                Console.WriteLine(problems.Count == 0 ? "Schema matches the models." : $"{problems.Count} problem(s) found.");
                return problems.Count == 0 ? 0 : 1;

            case "queue:work":
                using (var stop = new CancellationTokenSource())
                {
                    Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
                    Console.WriteLine("Processing jobs. Press Ctrl+C to stop after the current job.");
                    await root.GetRequiredService<Worker>().Run(
                        (options.GetValueOrDefault("queue") ?? "default").Split(','),
                        options.GetValueOrDefault("connection"),
                        TimeSpan.FromSeconds(int.Parse(options.GetValueOrDefault("sleep") ?? "3")),
                        stop.Token,
                        stopWhenEmpty: options.ContainsKey("stop-when-empty"));
                }
                return 0;

            case "queue:failed":
                var failed = await FailedQueue(scope).FailedJobs();
                foreach (var job in failed)
                    Console.WriteLine($"  #{job.Id,-5} {job.FailedAt:u}  {job.Queue,-10} {JobSerializer.Read(job.Payload).DisplayName}");
                Console.WriteLine($"{failed.Count} failed job(s).");
                return 0;

            case "queue:retry":
                var target = positional.FirstOrDefault() ?? throw new ArgumentException("Usage: queue:retry <id|all>");
                var count = await FailedQueue(scope).Retry(target == "all" ? null : long.Parse(target));
                Console.WriteLine($"{count} job(s) pushed back onto the queue.");
                return 0;

            case "queue:flush":
                Console.WriteLine($"{await FailedQueue(scope).Flush()} failed job(s) deleted.");
                return 0;

            case "route:list":
                foreach (var route in root.GetRequiredService<RouteRegistry>().All) Console.WriteLine($"  {route}");
                return 0;

            default:
                Console.Error.WriteLine($"Unknown command '{name}'.");
                return 1;
        }
    }

    static DatabaseQueue FailedQueue(IServiceProvider scope) => ((QueueManager)scope.GetRequiredService<IQueue>()).Failed();

    static void Print(string verb, List<string> migrations)
    {
        if (migrations.Count == 0) Console.WriteLine("Nothing to do.");
        foreach (var migration in migrations) Console.WriteLine($"  {verb}: {migration}");
    }
}
