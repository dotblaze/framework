using System.Collections;
using System.Text.Json;

namespace DotBlaze;

/// <summary>Typed property paths shared by browser updates and parent/child bindings.</summary>
internal static class LiveBinding
{
    static string[] Parts(string path)
    {
        var parts = path.Split('.');
        if (parts.Any(p => p.Length == 0 || p is "__proto__" or "prototype" or "constructor"))
            throw new LiveException($"Invalid property path '{path}'.");
        return parts;
    }

    public static object? Read(LiveComponent component, string path)
    {
        var parts = Parts(path);
        var root = LiveType.Of(component.GetType()).Property(parts[0]) ?? throw new LiveException($"Unknown property '{path}'.");
        object? value = root.GetValue(component);
        for (var i = 1; i < parts.Length; i++) value = Member(value, parts[i], path).Get();
        return value;
    }

    public static (PropertyInfo Property, object? Value) Parse(LiveComponent component, string path, JsonElement value, bool fromParent = false)
    {
        var parts = Parts(path);
        var prop = LiveType.Of(component.GetType()).Property(parts[0]) ?? throw new LiveException($"Unknown property '{path}'.");
        if (!fromParent && (LiveType.IsLocked(prop) || prop.IsDefined(typeof(ReactiveAttribute))))
            throw new LiveException($"The {prop.Name} property is locked and cannot be updated from the browser.", 403);
        var old = prop.GetValue(component);
        object? parsed;
        if (parts.Length == 1) parsed = Convert(value, prop.PropertyType);
        else
        {
            parsed = JsonSerializer.Deserialize(JsonSerializer.Serialize(old, prop.PropertyType, LiveJson.Options), prop.PropertyType, LiveJson.Options);
            parsed = Replace(parsed, parts, 1, value, path);
        }
        if (!fromParent) CheckLocked(old, parsed, prop.PropertyType);
        return (prop, parsed);
    }

    static object? Convert(JsonElement value, Type type) =>
        value.ValueKind == JsonValueKind.String && value.GetString() == "" && Nullable.GetUnderlyingType(type) is not null
            ? null : value.Deserialize(type, LiveJson.Options);

    static object Replace(object? target, string[] parts, int index, JsonElement value, string path)
    {
        var member = Member(target, parts[index], path);
        member.Set(index == parts.Length - 1 ? Convert(value, member.Type) : Replace(member.Get(), parts, index + 1, value, path));
        return target!;
    }

    sealed record Slot(Type Type, Func<object?> Get, Action<object?> Set);

    static Slot Member(object? target, string name, string path)
    {
        if (target is null) throw new LiveException($"Cannot bind '{path}' through a null value.");
        var type = target.GetType();
        if (ModelJson.IsModel(type)) throw new LiveException($"Model properties cannot be updated through '{path}'.", 403);
        if (target is IList list)
        {
            if (!int.TryParse(name, out var index) || index < 0 || index >= list.Count)
                throw new LiveException($"Invalid list index in '{path}'.");
            var itemType = type.IsArray ? type.GetElementType()! : type.GetInterfaces().First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>)).GetGenericArguments()[0];
            return new(itemType, () => list[index], v => list[index] = v);
        }
        if (target is IDictionary dictionary)
        {
            var args = type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>))?.GetGenericArguments();
            if (args is null || args[0] != typeof(string)) throw new LiveException($"'{path}' needs a dictionary with string keys.");
            return new(args[1], () => dictionary[name], v => dictionary[name] = v);
        }
        var prop = type.GetProperties().FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
            && p.GetMethod is { IsPublic: true } && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0);
        if (prop is null) throw new LiveException($"Unknown property '{path}'.");
        if (LiveType.IsLocked(prop) || prop.IsDefined(typeof(ReactiveAttribute)))
            throw new LiveException($"The {prop.Name} property is locked.", 403);
        return new(prop.PropertyType, () => prop.GetValue(target), v => prop.SetValue(target, v));
    }

    // Replacing an entire DTO must not bypass a lock on one of its nested properties.
    static void CheckLocked(object? old, object? next, Type type, int depth = 0)
    {
        if (depth > 32) throw new LiveException("Property nesting is too deep.");
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (old is null && next is null || type == typeof(string) || type.IsPrimitive || type.IsEnum) return;
        if (ModelJson.IsModel(type))
        {
            if (!Equal(old, next, type)) throw new LiveException("Model properties are locked.", 403);
            return;
        }
        if (old is IDictionary || next is IDictionary)
        {
            var before = old as IDictionary;
            var after = next as IDictionary;
            var item = type.GetInterfaces().First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IDictionary<,>)).GetGenericArguments()[1];
            foreach (var key in (before?.Keys.Cast<object>() ?? []).Union(after?.Keys.Cast<object>() ?? []))
                CheckLocked(before?[key], after?[key], item, depth + 1);
        }
        else if (old is IList || next is IList)
        {
            var before = old as IList;
            var after = next as IList;
            var item = type.IsArray ? type.GetElementType()! : type.GetInterfaces().First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>)).GetGenericArguments()[0];
            for (var i = 0; i < Math.Max(before?.Count ?? 0, after?.Count ?? 0); i++)
                CheckLocked(i < before?.Count ? before[i] : null, i < after?.Count ? after[i] : null, item, depth + 1);
        }
        else foreach (var prop in type.GetProperties().Where(p => p.GetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0
            && (p.SetMethod is { IsPublic: true } || p.IsDefined(typeof(LockedAttribute)) || p.IsDefined(typeof(ReactiveAttribute)))))
        {
            var a = old is null ? null : prop.GetValue(old);
            var b = next is null ? null : prop.GetValue(next);
            if (LiveType.IsLocked(prop) || prop.IsDefined(typeof(ReactiveAttribute)))
            {
                if (!Equal(a, b, prop.PropertyType)) throw new LiveException($"The {prop.Name} property is locked.", 403);
            }
            else CheckLocked(a, b, prop.PropertyType, depth + 1);
        }
    }

    static bool Equal(object? a, object? b, Type type) =>
        a is null || b is null ? a is null && b is null :
            JsonSerializer.Serialize(a, type, LiveJson.Options) == JsonSerializer.Serialize(b, type, LiveJson.Options);
}
