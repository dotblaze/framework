namespace DotBlaze;

// Built-in commands. They use the same Command base class as application commands.

internal sealed class MigrateCommand : Command
{
    public override string Signature => "migrate {--seed : Run DatabaseSeeder afterwards} {--seeder= : Seeder to run with --seed}";
    public override string Description => "Run pending migrations";

    public override async Task<int> Handle()
    {
        Migrations.Print(this, "Migrated", await ServiceScope.Current.GetRequiredService<Migrator>().Migrate());
        return await Migrations.SeedIfAsked(this, Flag("seed"), Option("seeder"));
    }
}

internal sealed class MigrateFreshCommand : Command
{
    public override string Signature => "migrate:fresh {--seed : Run DatabaseSeeder afterwards} {--seeder= : Seeder to run with --seed}";
    public override string Description => "Drop all tables on the default connection and re-run all migrations";

    public override async Task<int> Handle()
    {
        Migrations.Print(this, "Migrated", await ServiceScope.Current.GetRequiredService<Migrator>().Fresh());
        return await Migrations.SeedIfAsked(this, Flag("seed"), Option("seeder"));
    }
}

internal sealed class MigrateRollbackCommand : Command
{
    public override string Signature => "migrate:rollback";
    public override string Description => "Roll back the last migration batch";

    public override async Task<int> Handle()
    {
        Migrations.Print(this, "Rolled back", await ServiceScope.Current.GetRequiredService<Migrator>().Rollback());
        return 0;
    }
}

internal sealed class MigrateResetCommand : Command
{
    public override string Signature => "migrate:reset";
    public override string Description => "Roll back all migrations";

    public override async Task<int> Handle()
    {
        Migrations.Print(this, "Rolled back", await ServiceScope.Current.GetRequiredService<Migrator>().Rollback(all: true));
        return 0;
    }
}

internal sealed class MigrateStatusCommand : Command
{
    public override string Signature => "migrate:status";
    public override string Description => "Show which migrations have run";

    public override async Task<int> Handle()
    {
        foreach (var (migration, batch) in await ServiceScope.Current.GetRequiredService<Migrator>().Status())
            Line($"  {(batch is null ? "Pending" : $"Ran [{batch}]"),-10} {migration}");
        return 0;
    }
}

internal sealed class DbCheckCommand : Command
{
    public override string Signature => "db:check";
    public override string Description => "Compare models with the database schema";

    public override async Task<int> Handle()
    {
        var problems = await ServiceScope.Current.GetRequiredService<SchemaChecker>().Problems();
        foreach (var problem in problems) Line($"  {problem}");
        Line(problems.Count == 0 ? "Schema matches the models." : $"{problems.Count} problem(s) found.");
        return problems.Count == 0 ? 0 : 1;
    }
}

internal sealed class DbSeedCommand : Command
{
    public override string Signature => "db:seed {--class= : Seeder class to run [default: DatabaseSeeder]}";
    public override string Description => "Seed the database";

    public override async Task<int> Handle()
    {
        Info($"  Seeded: {await ServiceScope.Current.GetRequiredService<SeederRunner>().Run(Option("class"))}");
        return 0;
    }
}

internal sealed class QueueWorkCommand : Command
{
    public override string Signature =>
        "queue:work {--queue=default : Queues to work, in priority order (comma separated)} {--connection= : Queue connection} " +
        "{--sleep=3 : Seconds to wait when the queue is empty} {--stop-when-empty : Stop when the queue is empty} " +
        "{--memory=0 : Stop once the process uses this many megabytes (exit code 12)} {--max-jobs=0 : Stop after this many jobs} " +
        "{--max-time=0 : Stop after this many seconds} {--tries= : Tries for jobs that set none} " +
        "{--backoff= : Retry delays in seconds for jobs that set none (comma separated)} {--timeout= : Seconds a job that sets no Timeout may run} " +
        "{--supervised : Run under queue:manager (stop on \"stop\" or end of input, report job times)}";
    public override string Description => "Process jobs on the queue";

    public override async Task<int> Handle()
    {
        var supervised = Flag("supervised");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Stopping);
        if (supervised) SupervisedWorker.WatchInput(System.Console.In, stop);

        var options = new WorkerOptions
        {
            Memory = int.Parse(Option("memory")!),
            MaxJobs = int.Parse(Option("max-jobs")!),
            MaxTime = int.Parse(Option("max-time")!) is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : null,
            Tries = Option("tries") is { } tries ? int.Parse(tries) : null,
            Backoff = Option("backoff") is { } backoff ? [.. backoff.Split(',').Select(int.Parse)] : null,
            Timeout = Option("timeout") is { } timeout && int.Parse(timeout) > 0 ? TimeSpan.FromSeconds(int.Parse(timeout)) : null,
            StopOnRestart = true,
            JobProcessed = supervised ? SupervisedWorker.Report(Out) : null,
        };

        if (!supervised) Info("Processing jobs. Ctrl+C or SIGTERM stops after the current job.");
        var reason = await ServiceScope.Current.GetRequiredService<Worker>().Run(
            Option("queue")!.Split(','), Option("connection"), TimeSpan.FromSeconds(int.Parse(Option("sleep")!)), stop.Token,
            stopWhenEmpty: Flag("stop-when-empty"), exitOnStuckJob: true, options: options);
        return reason == WorkerStopReason.Memory ? 12 : 0;
    }
}

internal sealed class QueueFailedCommand : Command
{
    public override string Signature => "queue:failed";
    public override string Description => "List failed jobs";

    public override async Task<int> Handle()
    {
        var failed = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Failed().FailedJobs();
        foreach (var job in failed)
            Line($"  #{job.Id,-5} {job.FailedAt:u}  {job.Queue,-10} {JobSerializer.Read(job.Payload).DisplayName}");
        Line($"{failed.Count} failed job(s).");
        return 0;
    }
}

internal sealed class QueueRetryCommand : Command
{
    public override string Signature => "queue:retry {id : Failed job id, or \"all\"}";
    public override string Description => "Push failed jobs back onto their queue";

    public override async Task<int> Handle()
    {
        var target = Argument("id")!;
        if (target != "all" && !long.TryParse(target, out _))
        {
            Error("Usage: queue:retry <id|all>");
            return 1;
        }
        var count = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Retry(target == "all" ? null : long.Parse(target));
        Info($"{count} job(s) pushed back onto the queue.");
        return 0;
    }
}

internal sealed class QueueFlushCommand : Command
{
    public override string Signature => "queue:flush";
    public override string Description => "Delete all failed jobs";

    public override async Task<int> Handle()
    {
        var deleted = await ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Failed().Flush();
        Info($"{deleted} failed job(s) deleted.");
        return 0;
    }
}

internal sealed class CacheClearCommand : Command
{
    public override string Signature => "cache:clear {store? : Cache store (default: cache.default)}";
    public override string Description => "Flush the application cache";

    public override async Task<int> Handle()
    {
        await Cache.Store(Argument("store")).Flush();
        Info("Application cache cleared.");
        return 0;
    }
}

internal sealed class RouteListCommand : Command
{
    public override string Signature => "route:list";
    public override string Description => "List registered routes";

    public override Task<int> Handle()
    {
        foreach (var route in ServiceScope.Current.GetRequiredService<RouteRegistry>().All) Line($"  {route}");
        return Task.FromResult(0);
    }
}

// `list` is answered by the runner (it needs every command's signature); this entry only shows it in the list.
internal sealed class ListCommand : Command
{
    public override string Signature => "list";
    public override string Description => "List commands";
    public override Task<int> Handle() => Task.FromResult(0);
}

internal static class Migrations
{
    public static void Print(Command command, string verb, List<string> migrations)
    {
        if (migrations.Count == 0) command.Line("Nothing to do.");
        foreach (var migration in migrations) command.Line($"  {verb}: {migration}");
    }

    public static async Task<int> SeedIfAsked(Command command, bool seed, string? seeder)
    {
        if (!seed) return 0;
        Print(command, "Seeded", [await ServiceScope.Current.GetRequiredService<SeederRunner>().Run(seeder)]);
        return 0;
    }
}

internal sealed class KeyGenerateCommand(IHostEnvironment env, IConfiguration config) : Command
{
    public override string Signature => "key:generate {--show : Print the key instead of writing it} {--force : Replace a key that is already set}";
    public override string Description => "Set APP_KEY in .env to a new random application key";

    public override async Task<int> Handle()
    {
        var key = AppKey.Generate();
        if (Flag("show"))
        {
            Info(key);
            return 0;
        }

        var path = Path.Combine(env.ContentRootPath, ".env");
        var example = Path.Combine(env.ContentRootPath, ".env.example");
        var lines = File.Exists(path) ? (await File.ReadAllLinesAsync(path)).ToList()
            : File.Exists(example) ? (await File.ReadAllLinesAsync(example)).ToList()
            : [];
        var index = lines.FindIndex(l => l.TrimStart().StartsWith("APP_KEY=", StringComparison.Ordinal));
        var existing = index >= 0 ? lines[index].Split('=', 2)[1].Trim().Trim('"', '\'') : "";
        if (existing.Length > 0 && !Flag("force"))
        {
            Error("APP_KEY is already set. To replace it, first add the current key to APP_PREVIOUS_KEYS, so that logins and encrypted data stay valid, and then use --force.");
            Error("To replace it anyway, run `key:generate --force`.");
            return 1;
        }

        if (index >= 0) lines[index] = $"APP_KEY={key}";
        else lines.Insert(lines.TakeWhile(l => l.TrimStart().StartsWith('#')).Count(), $"APP_KEY={key}");
        await File.WriteAllLinesAsync(path, lines);
        Info("Application key set in .env.");
        if (config["app:key"] is null && !ConfigLoader.ReadVariables.ContainsKey("APP_KEY"))
            Error("config/App.cs does not read it yet: add `key = Env(\"APP_KEY\")` to AppConfig.Values().");
        return 0;
    }
}
