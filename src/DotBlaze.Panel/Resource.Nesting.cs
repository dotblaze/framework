using DotBlaze.Panel.Resources;

namespace DotBlaze.Panel;

public abstract partial class Resource
{
    public virtual Type? ParentResource => null;
    public virtual ParentResourceRegistration? GetParentResourceRegistration() => ParentResource is { } type ? new(type) : null;
    public virtual IReadOnlyDictionary<string, Type> GetRelationManagers() => GetRelations().ToDictionary(t => t.Name);
    public virtual string RecordTitle(object record) => record.GetType().GetProperty("Title")?.GetValue(record)?.ToString()
        ?? record.GetType().GetProperty("Name")?.GetValue(record)?.ToString() ?? ModelLabel;
    internal abstract Type ModelType { get; }
    internal abstract Task<object> FindParentRecord(string id);
    internal abstract string ParentRelationshipName { get; }
    public object? ParentRecord { get; internal set; }
    internal Resource? ParentDefinition { get; set; }
}
