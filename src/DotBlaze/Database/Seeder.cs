namespace DotBlaze;

/// <summary>
/// Fills the database with data. <c>db:seed</c> runs <c>DatabaseSeeder</c> (or <c>--class=Name</c>),
/// which calls the other seeders. Facades and models work as usual inside <see cref="Run"/>.
/// </summary>
public abstract class Seeder
{
    public abstract Task Run();

    /// <summary>Run other seeders in order.</summary>
    protected static async Task Call(params Type[] seeders)
    {
        foreach (var type in seeders)
        {
            if (!typeof(Seeder).IsAssignableFrom(type)) throw new ArgumentException($"{type.Name} is not a Seeder.", nameof(seeders));
            await ((Seeder)ActivatorUtilities.CreateInstance(ServiceScope.Current, type)).Run();
        }
    }

    protected static Task Call<TSeeder>() where TSeeder : Seeder => Call(typeof(TSeeder));
}

/// <summary>Finds and runs seeders from the application assembly.</summary>
internal sealed class SeederRunner(AppAssembly app)
{
    public const string Default = "DatabaseSeeder";

    /// <summary>Run a seeder by class name (simple or full name). Returns the full name of the seeder that ran.</summary>
    public async Task<string> Run(string? name = null)
    {
        name ??= Default;
        var matches = app.Types(typeof(Seeder)).Where(t => t.Name == name || t.FullName == name).ToList();
        var type = matches.Count switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException($"Seeder '{name}' not found. Create a class {name} : Seeder in database/seeders."),
            _ => throw new InvalidOperationException($"Seeder name '{name}' is ambiguous; use the full name: {string.Join(", ", matches.Select(m => m.FullName))}."),
        };
        await ((Seeder)ActivatorUtilities.CreateInstance(ServiceScope.Current, type)).Run();
        return type.FullName!;
    }
}
