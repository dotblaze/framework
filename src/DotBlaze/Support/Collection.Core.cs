using System.Collections;
using System.Dynamic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotBlaze.Support;

/// <summary>An ordered, keyed Laravel-style collection. Enumeration yields values; Pairs exposes keys.</summary>
[JsonConverter(typeof(CollectionJsonConverter))]
public partial class Collection<T> : DynamicObject, IEnumerable<T>, IKeyedCollection
{
    protected OrderedDictionary<object, T>? items;
    long nextIndex;
    public Collection() : this(System.Array.Empty<T>()) { }
    public Collection(IEnumerable<T> source)
    {
        ArgumentNullException.ThrowIfNull(source);
        items = new();
        if (source is Collection<T> collection)
            foreach (var p in collection.Pairs()) Put(p.Key, p.Value);
        else
        {
            var i = 0;
            foreach (var value in source) items[i++] = value;
            nextIndex = i;
        }
    }
    protected Collection(bool deferred) { }
    public static Collection<T> FromPairs(IEnumerable<KeyValuePair<object, T>> source)
    {
        var result = new Collection<T>();
        foreach (var p in source) result.Put(p.Key, p.Value);
        return result;
    }
    public virtual IEnumerable<KeyValuePair<object, T>> Pairs() => items!;
    IEnumerable<KeyValuePair<object, object?>> IKeyedCollection.UntypedPairs() => Pairs().Select(p => new KeyValuePair<object, object?>(p.Key, p.Value));
    void IKeyedCollection.PutValue(object key, object? value) => Put(key, (T)value!);
    void IKeyedCollection.ForgetKey(object key) => Forget(key);
    protected virtual Collection<R> New<R>(Func<IEnumerable<KeyValuePair<object, R>>> source) => Collection<R>.FromPairs(source());
    protected Collection<T> New(Func<IEnumerable<KeyValuePair<object, T>>> source) => New<T>(source);
    protected Collection<R> Sequence<R>(Func<IEnumerable<R>> source) => New(() => source().Select((v, i) => new KeyValuePair<object, R>(i, v)));
    public int Count => items?.Count ?? Pairs().Count();
    public T this[object key]
    {
        get => items is not null ? items[CollectionValues.Key(key)] :
            Pairs().First(p => Equals(p.Key, CollectionValues.Key(key))).Value;
        set => Put(key, value);
    }
    public IEnumerator<T> GetEnumerator() => Pairs().Select(p => p.Value).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    public object All() => CollectionValues.Array(Pairs().Select(p => new KeyValuePair<object, object?>(p.Key, p.Value)), false);
    public object ToArray() => CollectionValues.Array(Pairs().Select(p => new KeyValuePair<object, object?>(p.Key, p.Value)), true);
    public string ToJson(JsonSerializerOptions? options = null) => JsonSerializer.Serialize(ToArray(), options ?? ModelJson.Options);
    public string ToPrettyJson() => ToJson(new JsonSerializerOptions(ModelJson.Options) { WriteIndented = true });
    public override string ToString() => ToJson();
    public Collection<T> Collect() => FromPairs(Pairs());
    public LazyCollection<T> Lazy() => LazyCollection<T>.FromPairs(() => Pairs());
    public bool IsEmpty() => !Pairs().Any();
    public bool IsNotEmpty() => !IsEmpty();
    public Collection<object> Keys() => Sequence(() => Pairs().Select(p => p.Key));
    public Collection<T> Values() => Sequence(() => this);

    public Collection<R> Map<R>(Func<T, R> callback) => Map((value, _) => callback(value));
    public Collection<R> Map<R>(Func<T, object, R> callback) => New(() => Pairs().Select(p => new KeyValuePair<object, R>(p.Key, callback(p.Value, p.Key))));
    public Collection<T> Filter(Func<T, bool>? callback = null) => Filter((value, _) => callback?.Invoke(value) ?? CollectionValues.Truth(value));
    public Collection<T> Filter(Func<T, object, bool> callback) => New(() => Pairs().Where(p => callback(p.Value, p.Key)));
    public Collection<T> Reject(Func<T, bool> callback) => Filter(v => !callback(v));
    public Collection<T> Reject(Func<T, object, bool> callback) => Filter((v, k) => !callback(v, k));
    public Collection<T> Reject() => Reject(true);
    public Collection<T> Reject(object? value) => Filter(v => !CollectionValues.Equal(v, value));
    public Collection<T> Where(Func<T, bool> callback) => Filter(callback);
    public Collection<T> Where(string key) => Filter(v => CollectionValues.Truth(Functions.DataGet(v, key)));
    public Collection<T> Where(string key, object? value) => Where(key, "=", value);
    public Collection<T> Where(string key, string op, object? value) => Filter(v => CollectionValues.Test(Functions.DataGet(v, key), op, value));
    public Collection<T> WhereStrict(string key, object? value) => Where(key, "===", value);
    public Collection<T> WhereNull(string? key = null) => Filter(v => Functions.DataGet(v, key) is null);
    public Collection<T> WhereNotNull(string? key = null) => Filter(v => Functions.DataGet(v, key) is not null);
    public Collection<T> WhereIn(string? key, IEnumerable values, bool strict = false)
    {
        var choices = values.Cast<object?>().ToArray();
        return Filter(v => choices.Any(c => CollectionValues.Equal(Functions.DataGet(v, key), c, strict)));
    }
    public Collection<T> WhereInStrict(string? key, IEnumerable values) => WhereIn(key, values, true);
    public Collection<T> WhereNotIn(string? key, IEnumerable values, bool strict = false)
    {
        var choices = values.Cast<object?>().ToArray();
        return Filter(v => !choices.Any(c => CollectionValues.Equal(Functions.DataGet(v, key), c, strict)));
    }
    public Collection<T> WhereNotInStrict(string? key, IEnumerable values) => WhereNotIn(key, values, true);
    public Collection<T> WhereBetween(string? key, object? min, object? max) => Filter(v =>
        CollectionValues.Compare(Functions.DataGet(v, key), min) >= 0 && CollectionValues.Compare(Functions.DataGet(v, key), max) <= 0);
    public Collection<T> WhereBetween(string? key, object?[] bounds) => WhereBetween(key, bounds[0], bounds[1]);
    public Collection<T> WhereBetween(string? key, IEnumerable bounds)
    {
        var range = bounds.Cast<object?>().ToArray();
        if (range.Length != 2) throw new ArgumentException("A range needs exactly two bounds.", nameof(bounds));
        return WhereBetween(key, range[0], range[1]);
    }
    public Collection<T> WhereNotBetween(string? key, object? min, object? max) => Filter(v =>
        CollectionValues.Compare(Functions.DataGet(v, key), min) < 0 || CollectionValues.Compare(Functions.DataGet(v, key), max) > 0);
    public Collection<T> WhereNotBetween(string? key, object?[] bounds) => WhereNotBetween(key, bounds[0], bounds[1]);
    public Collection<T> WhereNotBetween(string? key, IEnumerable bounds)
    {
        var range = bounds.Cast<object?>().ToArray();
        if (range.Length != 2) throw new ArgumentException("A range needs exactly two bounds.", nameof(bounds));
        return WhereNotBetween(key, range[0], range[1]);
    }
    public Collection<T> WhereInstanceOf(params Type[] types) => Filter(v => types.Any(t => t.IsInstanceOfType(v)));
    public Collection<T> Ensure(params Type[] types)
    {
        foreach (var p in Pairs())
            if (!types.Any(t => t.IsInstanceOfType(p.Value))) throw new InvalidOperationException($"Unexpected item type at key '{p.Key}'.");
        return this;
    }

    // object-backed dynamic results preserve Laravel's null for empty value-type collections as well.
    public dynamic? First(Func<T, bool>? callback = null, object? fallback = null) => First((v, _) => callback?.Invoke(v) ?? true, fallback);
    public dynamic? First(Func<T, object, bool> callback, object? fallback = null)
    {
        foreach (var p in Pairs()) if (callback(p.Value, p.Key)) return p.Value;
        return Resolve(fallback);
    }
    public dynamic? Last(Func<T, bool>? callback = null, object? fallback = null)
    {
        if (callback is null && items is not null) return items.Count == 0 ? Resolve(fallback) : items.GetAt(items.Count - 1).Value;
        object? result = null;
        var found = false;
        foreach (var p in Pairs()) if (callback?.Invoke(p.Value) ?? true) { result = p.Value; found = true; }
        return found ? result : Resolve(fallback);
    }
    public dynamic? Last(Func<T, object, bool> callback, object? fallback = null)
    {
        object? result = null;
        var found = false;
        foreach (var p in Pairs()) if (callback(p.Value, p.Key)) { result = p.Value; found = true; }
        return found ? result : Resolve(fallback);
    }
    public dynamic? FirstWhere(string key) => Where(key).First();
    public dynamic? FirstWhere(string key, object? value) => Where(key, value).First();
    public dynamic? FirstWhere(string key, string op, object? value) => Where(key, op, value).First();
    public T FirstOrFail(Func<T, bool>? callback = null)
    {
        foreach (var p in Pairs()) if (callback?.Invoke(p.Value) ?? true) return p.Value;
        throw new ItemNotFoundException();
    }
    public T FirstOrFail(string key, object? value) => Where(key, value).FirstOrFail();
    public T FirstOrFail(string key) => Where(key).FirstOrFail();
    public T FirstOrFail(string key, string op, object? value) => Where(key, op, value).FirstOrFail();
    public T Sole(Func<T, bool>? callback = null)
    {
        var matches = Filter(callback ?? (_ => true));
        var found = (items is null ? matches.Take(2) : matches).Collect();
        if (found.Count == 0) throw new ItemNotFoundException();
        if (found.Count != 1) throw new MultipleItemsFoundException(found.Count);
        return found.FirstOrFail();
    }
    public T Sole(string key, object? value) => Where(key, value).Sole();
    public T Sole(string key) => Where(key).Sole();
    public T Sole(string key, string op, object? value) => Where(key, op, value).Sole();
    public bool HasSole(Func<T, bool>? callback = null) => Filter(callback ?? (_ => true)).Take(2).Count == 1;
    public bool HasSole(string key, object? value) => Where(key, value).HasSole();
    public bool HasSole(string key, string op, object? value) => Where(key, op, value).HasSole();
    public bool HasSole(string key) => Where(key).HasSole();
    public bool HasMany(Func<T, bool>? callback = null) => Filter(callback ?? (_ => true)).Take(2).Count > 1;
    public bool HasMany(string key, object? value) => Where(key, value).HasMany();
    public bool HasMany(string key, string op, object? value) => Where(key, op, value).HasMany();
    public bool HasMany(string key) => Where(key).HasMany();
    public bool Contains(object? value) => Pairs().Any(p => CollectionValues.Equal(p.Value, value));
    public bool Contains(Func<T, bool> callback) => Pairs().Any(p => callback(p.Value));
    public bool Contains(Func<T, object, bool> callback) => Pairs().Any(p => callback(p.Value, p.Key));
    public bool Contains(string key, object? value) => Where(key, value).IsNotEmpty();
    public bool Contains(string key, string op, object? value) => Where(key, op, value).IsNotEmpty();
    public bool ContainsStrict(object? value) => Pairs().Any(p => CollectionValues.Equal(p.Value, value, true));
    public bool ContainsStrict(Func<T, bool> callback) => Contains(callback);
    public bool ContainsStrict(Func<T, object, bool> callback) => Contains(callback);
    public bool ContainsStrict(string key, object? value) => WhereStrict(key, value).IsNotEmpty();
    public bool DoesntContain(object? value) => !Contains(value);
    public bool DoesntContain(Func<T, bool> callback) => !Contains(callback);
    public bool DoesntContain(string key, object? value) => !Contains(key, value);
    public bool DoesntContain(string key, string op, object? value) => !Contains(key, op, value);
    public bool DoesntContainStrict(object? value) => !ContainsStrict(value);
    public bool DoesntContainStrict(Func<T, bool> callback) => !Contains(callback);
    public bool DoesntContainStrict(string key, object? value) => !ContainsStrict(key, value);
    public bool Some(object? value) => Contains(value);
    public bool Some(Func<T, bool> callback) => Contains(callback);
    public bool Some(string key, object? value) => Contains(key, value);
    public bool Some(string key, string op, object? value) => Contains(key, op, value);
    public bool Every(Func<T, bool> callback) => Pairs().All(p => callback(p.Value));
    public bool Every(Func<T, object, bool> callback) => Pairs().All(p => callback(p.Value, p.Key));
    public bool Every(string key, object? value) => Every(v => CollectionValues.Equal(Functions.DataGet(v, key), value));
    public bool Every(string key) => Every(v => CollectionValues.Truth(Functions.DataGet(v, key)));
    public bool Every(string key, string op, object? value) => Every(v => CollectionValues.Test(Functions.DataGet(v, key), op, value));
    public bool Has(params object[] keys)
    {
        if (items is not null) return CollectionValues.KeyList(keys).All(k => items.ContainsKey(CollectionValues.Key(k)));
        var remaining = CollectionValues.KeyList(keys).Select(CollectionValues.Key).ToHashSet();
        if (remaining.Count == 0) return true;
        foreach (var p in Pairs()) if (remaining.Remove(p.Key) && remaining.Count == 0) return true;
        return false;
    }
    public bool HasAny(params object[] keys)
    {
        if (items is not null) return CollectionValues.KeyList(keys).Any(k => items.ContainsKey(CollectionValues.Key(k)));
        var wanted = CollectionValues.KeyList(keys).Select(CollectionValues.Key).ToHashSet();
        return Pairs().Any(p => wanted.Contains(p.Key));
    }
    public dynamic? Get(object? key, object? fallback = null)
    {
        var normalized = CollectionValues.Key(key);
        if (items is not null) return items.TryGetValue(normalized, out var value) ? value : Resolve(fallback);
        if (key is null) return null;
        foreach (var p in Pairs()) if (CollectionValues.Equal(p.Key, key)) return p.Value;
        return Resolve(fallback);
    }
    public dynamic? Value(string key, object? fallback = null)
    {
        foreach (var p in Pairs())
        {
            var value = Functions.DataGet(p.Value, key, Missing);
            if (!ReferenceEquals(value, Missing)) return value;
        }
        return Resolve(fallback);
    }
    public dynamic Search(object? value, bool strict = false) => Search(v => CollectionValues.Equal(v, value, strict));
    public dynamic Search(Func<T, bool> callback)
    {
        foreach (var p in Pairs()) if (callback(p.Value)) return p.Key;
        return false;
    }
    public dynamic Search(Func<T, object, bool> callback)
    {
        foreach (var p in Pairs()) if (callback(p.Value, p.Key)) return p.Key;
        return false;
    }
    public dynamic? Before(object? value, bool strict = false) => Before(v => CollectionValues.Equal(v, value, strict));
    public dynamic? Before(Func<T, bool> callback)
    {
        object? previous = null;
        foreach (var p in Pairs()) { if (callback(p.Value)) return previous; previous = p.Value; }
        return null;
    }
    public dynamic? After(object? value, bool strict = false) => After(v => CollectionValues.Equal(v, value, strict));
    public dynamic? After(Func<T, bool> callback)
    {
        var found = false;
        foreach (var p in Pairs()) { if (found) return p.Value; found = callback(p.Value); }
        return null;
    }
    static object? Resolve(object? value) => value is Delegate callback && callback.Method.GetParameters().Length == 0 ? callback.DynamicInvoke() : value;
}

public static class Collection
{
    public static Collection<object?> Make(object? source = null) => Collection<object?>.FromPairs(CollectionValues.Pairs(source));
    public static Collection<T> Make<T>(IEnumerable<T> source) => new(source);
    public static Collection<object?> Wrap(object? value) => value is null ? new() :
        value is IKeyedCollection || value is System.Collections.IEnumerable && value is not string ? Make(value) : new([value]);
    public static object? Unwrap(object? value) => value is IKeyedCollection c ? CollectionValues.Array(c.UntypedPairs(), false) : value;
    public static Collection<object?> FromJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Make(document.RootElement);
    }
    public static Collection<int> Range(int from, int to, int step = 1) => LazyCollection.Range(from, to, step).Collect();
    public static Collection<int> Times(int count) => count <= 0 ? new() : new(Enumerable.Range(1, count));
    public static Collection<T> Times<T>(int count, Func<int, T> callback) => Times(count).Map(callback);
}

internal sealed class CollectionJsonConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeof(IKeyedCollection).IsAssignableFrom(typeToConvert);
    public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(type))!;
    sealed class Converter<TCollection> : JsonConverter<TCollection> where TCollection : IKeyedCollection
    {
        public override TCollection? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            throw new NotSupportedException("Use Collection.FromJson to read a keyed collection.");
        public override void Write(Utf8JsonWriter writer, TCollection value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, CollectionValues.Array(value.UntypedPairs(), true), options);
    }
}
