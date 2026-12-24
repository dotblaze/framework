namespace DotBlaze;

/// <summary>
/// A model whose old rows <c>model:prune</c> deletes. Each row is loaded and deleted with its events, for good even when the
/// model soft deletes. Use <see cref="IMassPrunable{T}"/> to delete them in one statement.
/// </summary>
public interface IPrunable<T> where T : Model<T>, new()
{
    /// <summary>The rows to delete: <c>Where(l => l.CreatedAt &lt; Date.Now.AddMonths(-1))</c>.</summary>
    Query<T> Prunable();

    /// <summary>Called on each model just before it is deleted, for example to delete its files.</summary>
    Task Pruning() => Task.CompletedTask;
}

/// <summary>Like <see cref="IPrunable{T}"/>, but the rows are deleted without loading them: no events and no <c>Pruning</c>.</summary>
public interface IMassPrunable<T> where T : Model<T>, new()
{
    Query<T> Prunable();
}

/// <summary>Dispatched when <c>model:prune</c> has deleted rows of a model.</summary>
public sealed record ModelsPruned(Type Model, int Count);

internal sealed class ModelPruneCommand(AppAssembly app) : Command
{
    public override string Signature => "model:prune {--model= : Only these models, separated by commas} {--except= : All but these models} {--chunk=1000 : How many models to load at a time} {--pretend : Show how many rows would be deleted}";
    public override string Description => "Delete the rows that prunable models no longer need";

    static bool Has(Type type, Type definition) => type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition && i.GenericTypeArguments[0] == type);

    public override async Task<int> Handle()
    {
        if (!int.TryParse(Option("chunk"), out var chunk) || chunk < 1) { Error("--chunk is a number of models."); return 1; }
        string[] only = Names("model"), except = Names("except");
        if (only.Length > 0 && except.Length > 0) { Error("Use --model or --except, not both."); return 1; }
        var models = app.Types(typeof(Model<>)).Where(t => Has(t, typeof(IPrunable<>)) || Has(t, typeof(IMassPrunable<>))).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        if (only.Concat(except).FirstOrDefault(name => !models.Any(m => Named(m, name))) is { } unknown) { Error($"{unknown} is not a prunable model."); return 1; }
        models = models.Where(m => only.Length > 0 ? only.Any(n => Named(m, n)) : !except.Any(n => Named(m, n))).ToList();
        if (models.Count == 0) { Info("No prunable models found."); return 0; }

        var failed = false;
        foreach (var model in models)
        {
            var run = typeof(ModelPruneCommand).GetMethod(nameof(Prune), BindingFlags.NonPublic | BindingFlags.Instance)!.MakeGenericMethod(model);
            failed |= !await (Task<bool>)run.Invoke(this, [chunk, Flag("pretend")])!;
        }
        return failed ? 1 : 0;
    }

    string[] Names(string option) => Option(option)?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
    static bool Named(Type model, string name) => model.Name == name || model.FullName == name;

    async Task<bool> Prune<T>(int chunk, bool pretend) where T : Model<T>, new()
    {
        Query<T> Rows()
        {
            var model = new T();
            var query = model is IPrunable<T> single ? single.Prunable() : ((IMassPrunable<T>)(object)model).Prunable();
            return (model is ISoftDeletes ? query.WithTrashed() : query).OnWriteConnection();
        }
        if (pretend)
        {
            Info($"{await Rows().Count()} row(s) of {typeof(T).Name} would be deleted.");
            return true;
        }

        var (count, failures) = (0, 0);
        if (new T() is not IPrunable<T>) count = await Rows().ForceDelete();
        else
            await Rows().ChunkById(chunk, async models =>
            {
                foreach (var model in models)
                {
                    try
                    {
                        await ((IPrunable<T>)model).Pruning();
                        await model.ForceDelete();
                        count++;
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        failures++;
                        Log.Error(e, "A {Model} could not be pruned", typeof(T).Name);
                    }
                }
                return true;
            });
        if (count > 0) await Event.Dispatch(new ModelsPruned(typeof(T), count));
        Info($"{count} row(s) of {typeof(T).Name} deleted.");
        if (failures > 0) Error($"{failures} row(s) of {typeof(T).Name} could not be deleted, see the log.");
        return failures == 0;
    }
}
