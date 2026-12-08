using System.Reflection;
using DotBlaze.Panel.Contracts;
using DotBlaze.Support;

namespace DotBlaze.Panel;

/// <summary>Request-scoped panel identity. Never store tenant state on a singleton panel or plugin.</summary>
public sealed class PanelContext
{
    public PanelOptions? Panel { get; internal set; }
    public object? Tenant { get; internal set; }
    public string? TenantKey { get; internal set; }
    public IReadOnlyDictionary<string, string> ParentRecords { get; internal set; } = new Dictionary<string, string>();
    internal HashSet<string> Booted { get; } = [];
    public static PanelContext Current => Facade.Resolve<PanelContext>();
    /// <summary>The request's panel context, or null outside a request scope.</summary>
    public static PanelContext? CurrentOrNull => ServiceScope.TryCurrent?.GetService(typeof(PanelContext)) as PanelContext;
}

internal interface ITenantResolver
{
    Type ModelType { get; }
    string OwnershipRelationship { get; }
    string Key(object tenant);
    Task<object> Find(string key);
}

internal sealed class TenantResolver<T>(string relationship, string? slug) : ITenantResolver where T : Model<T>, new()
{
    public Type ModelType => typeof(T);
    public string OwnershipRelationship => relationship;
    string KeyName => slug ?? Facade.Resolve<DatabaseManager>().Context(typeof(T).GetCustomAttribute<ConnectionAttribute>()?.Name)
        .Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.Properties.Single().Name;
    public string Key(object tenant) => PropertyPath.Format(PropertyPath.Read(tenant, KeyName));
    public async Task<object> Find(string key)
    {
        object? value;
        try { value = PropertyPath.Convert(key, PropertyPath.Resolve(typeof(T), KeyName)[0].PropertyType); }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException) { throw new AuthorizationException(); }
        return await PropertyPath.WhereEquals(Model<T>.Query(), KeyName, value).FirstOrFail();
    }
}
