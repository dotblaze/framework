using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DotBlaze;

/// <summary>Can be set through mass assignment (Create/Update/Fill).</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class FillableAttribute : Attribute;

/// <summary>Cannot be set through mass assignment; other properties can.</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class GuardedAttribute : Attribute;

/// <summary>Excluded when the model is serialized to JSON.</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class HiddenAttribute : Attribute;

/// <summary>If present on any property, only properties marked with it are serialized.</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class VisibleAttribute : Attribute;

/// <summary>Computed (get-only) property that is included in JSON serialization.</summary>
[AttributeUsage(AttributeTargets.Property)] public sealed class AppendsAttribute : Attribute;

/// <summary>Database connection of this model (name in config/Database.cs).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ConnectionAttribute(string name) : Attribute { public string Name => name; }

/// <summary>
/// Property cast: an EF <see cref="ValueConverter"/> type (e.g. <see cref="JsonCast{T}"/>)
/// or an <see cref="ISetCast"/> run before save (e.g. <see cref="Hashed"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class CastAttribute(Type type) : Attribute { public Type Type => type; }

/// <summary>Cast that transforms the value before the model is saved.</summary>
public interface ISetCast { object? Set(object? value); }

/// <summary>Hashes the password on save; already hashed values are skipped (no double hashing).</summary>
public sealed class Hashed : ISetCast
{
    public object? Set(object? value) => value is string { Length: > 0 } s && !Hash.IsHashed(s) ? Hash.Make(s) : value;
}

/// <summary>Store an object as JSON (text column).</summary>
public sealed class JsonCast<T>() : ValueConverter<T, string>(
    v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
    s => JsonSerializer.Deserialize<T>(s, (JsonSerializerOptions?)null)!)
{
    // Mutable object: changes inside it must be detected, so compare via JSON.
    internal static ValueComparer<T> Comparer { get; } = new(
        (a, b) => JsonSerializer.Serialize(a, (JsonSerializerOptions?)null) == JsonSerializer.Serialize(b, (JsonSerializerOptions?)null),
        v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null).GetHashCode(),
        v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, (JsonSerializerOptions?)null), (JsonSerializerOptions?)null)!);
}

/// <summary>
/// Stores a string encrypted with <c>APP_KEY</c> (see <see cref="Crypt"/>), in a text column. The database cannot search it:
/// encrypting the same value twice gives different results.
/// </summary>
public sealed class Encrypted() : ValueConverter<string, string>(v => Crypt.Encrypt(v), s => Crypt.Decrypt<string>(s));

/// <summary>Stores an object, list, or other value as encrypted JSON, in a text column. See <see cref="Encrypted"/>.</summary>
public sealed class Encrypted<T>() : ValueConverter<T, string>(v => Crypt.Encrypt(v), s => Crypt.Decrypt<T>(s));

/// <summary>Model with soft delete: Delete() sets DeletedAt, and normal queries skip those rows.</summary>
public interface ISoftDeletes { DateTime? DeletedAt { get; set; } }

public sealed class ModelNotFoundException(Type model, object? id)
    : Exception($"{model.Name} with id '{id}' was not found.")
{
    public Type Model => model;
}

public sealed class MassAssignmentException(string message) : Exception(message);

/// <summary>An extra column on a many-to-many navigation's pivot table. Create it in the migration too.</summary>
[AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
public sealed class PivotColumnAttribute(string name, Type type) : Attribute
{
    public string Name => name;
    public Type Type => type;
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class PivotTimestampsAttribute : Attribute;
