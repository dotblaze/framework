using System.Collections.Concurrent;
using System.Dynamic;
using System.Reflection;

namespace DotBlaze.Support;

public partial class Collection<T>
{
    static readonly ConcurrentDictionary<string, Func<Collection<T>, object?[], object?>> macros = new(StringComparer.Ordinal);
    public static void Macro(string name, Func<Collection<T>, object?[], object?> callback)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(callback);
        macros[name] = callback;
    }
    public static void Macro(string name, Func<Collection<T>, object?> callback) => Macro(name, (collection, _) => callback(collection));
    public static bool HasMacro(string name) => macros.ContainsKey(name);
    public static void FlushMacros() => macros.Clear();
    public dynamic? InvokeMacro(string name, params object?[] arguments) => macros.TryGetValue(name, out var callback)
        ? callback(this, arguments) : throw new MissingMethodException($"No collection macro named '{name}'.");
    public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
    {
        if (!macros.TryGetValue(binder.Name, out var callback)) { result = null; return false; }
        result = callback(this, args ?? []);
        return true;
    }

    /// <summary>C# higher-order messages: collection.Higher.Map.Name or collection.Higher.Each.MarkAsVip().</summary>
    public dynamic Higher => new CollectionHigherOrder<T>(this);
}

internal sealed class CollectionHigherOrder<T>(Collection<T> collection) : DynamicObject
{
    public override bool TryGetMember(GetMemberBinder binder, out object? result)
    {
        result = new Message(collection, binder.Name);
        return true;
    }
    sealed class Message(Collection<T> collection, string operation) : DynamicObject
    {
        public override bool TryGetMember(GetMemberBinder binder, out object? result)
        {
            result = Apply(item => Functions.DataGet(item, binder.Name));
            return true;
        }
        public override bool TryInvokeMember(InvokeMemberBinder binder, object?[]? args, out object? result)
        {
            result = Apply(item =>
            {
                if (item is null) throw new InvalidOperationException($"Cannot call {binder.Name} on null.");
                try
                {
                    return item.GetType().InvokeMember(binder.Name, BindingFlags.InvokeMethod | BindingFlags.Public | BindingFlags.Instance,
                        null, item, args ?? []);
                }
                catch (TargetInvocationException e) when (e.InnerException is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    throw;
                }
            });
            return true;
        }
        object? Apply(Func<T, object?> value) => operation.ToLowerInvariant() switch
        {
            "map" => collection.Map(value),
            "flatmap" => collection.FlatMap(value),
            "each" => collection.Each(v => { value(v); }),
            "filter" => collection.Filter(v => CollectionValues.Truth(value(v))),
            "reject" => collection.Reject(v => CollectionValues.Truth(value(v))),
            "first" => collection.First(v => CollectionValues.Truth(value(v))),
            "contains" or "some" => collection.Contains(v => CollectionValues.Truth(value(v))),
            "every" => collection.Every(v => CollectionValues.Truth(value(v))),
            "sum" => collection.Sum(value),
            "avg" or "average" => collection.Avg(value),
            "min" => collection.Min(value),
            "max" => collection.Max(value),
            "groupby" => collection.GroupBy(value),
            "keyby" => collection.KeyBy(value),
            "sortby" => collection.SortBy(value),
            "sortbydesc" => collection.SortByDesc(value),
            "unique" => collection.Unique(value),
            "partition" => collection.Partition(v => CollectionValues.Truth(value(v))),
            "skipuntil" => collection.SkipUntil(v => CollectionValues.Truth(value(v))),
            "skipwhile" => collection.SkipWhile(v => CollectionValues.Truth(value(v))),
            "takeuntil" => collection.TakeUntil(v => CollectionValues.Truth(value(v))),
            "takewhile" => collection.TakeWhile(v => CollectionValues.Truth(value(v))),
            _ => throw new MissingMemberException($"'{operation}' is not a higher-order collection operation."),
        };
    }
}
