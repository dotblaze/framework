namespace DotBlaze.Actions.Imports;

public sealed class ImportColumn
{
    public required string Name { get; init; }
    public string LabelText { get; private set; } = "";
    public bool IsRequiredMapping { get; private set; }
    public Func<string, string?>? Validator { get; private set; }
    public static ImportColumn Make(string name) => new() { Name = name, LabelText = name };
    public ImportColumn Label(string text) { LabelText = text; return this; }
    public ImportColumn RequiredMapping(bool required = true) { IsRequiredMapping = required; return this; }
    public ImportColumn Rules(Func<string, string?> validator) { Validator = validator; return this; }
}

public abstract class Importer<T> where T : Model<T>, new()
{
    public abstract IReadOnlyList<ImportColumn> GetColumns();
    /// <summary>Return a matching record from the supplied scoped query, or null to create one.</summary>
    public virtual Task<T?> ResolveRecord(Query<T> query, IReadOnlyDictionary<string, string> data) => Task.FromResult<T?>(null);
    public virtual Task BeforeValidate(IDictionary<string, string> data) => Task.CompletedTask;
}

public sealed record ImportFailure(int Row, IReadOnlyDictionary<string, string> Data, string Error);
public sealed record ImportResult(int SuccessfulRows, IReadOnlyList<ImportFailure> Failures);
