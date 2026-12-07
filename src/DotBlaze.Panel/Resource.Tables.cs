namespace DotBlaze.Panel;

// Table members of resources that views and live components use without knowing the model type.
public abstract partial class Resource
{
    /// <summary>The resource's table (columns, filters, groups, layout and options).</summary>
    public virtual Tables.ITable? TableDefinition => null;
    /// <summary>Saves an inline-edited cell; returns a validation error, or null when saved.</summary>
    internal virtual Task<string?> UpdateColumnState(string id, string column, string value) => throw new AuthorizationException();
    /// <summary>Runs an empty state action; returns "create" when the action opens the create page.</summary>
    internal virtual Task<string?> RunEmptyStateAction(string name) => throw new AuthorizationException();
}
