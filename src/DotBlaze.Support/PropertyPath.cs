using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace DotBlaze.Support;

/// <summary>Resolve only developer-declared property paths. Request input must never choose a path.</summary>
public static class PropertyPath
{
    public static PropertyInfo[] Resolve(Type type, string path)
    {
        var properties = new List<PropertyInfo>();
        foreach (var part in path.Split('.'))
        {
            var property = type.GetProperty(part, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetMethod?.IsPublic != true || property.GetIndexParameters().Length != 0)
                throw new ArgumentException($"Unknown property '{path}' on {type.Name}.");
            properties.Add(property);
            type = property.PropertyType;
        }
        return properties.ToArray();
    }

    public static object? Read(object record, string path)
    {
        object? value = record;
        foreach (var property in Resolve(record.GetType(), path)) value = value is null ? null : property.GetValue(value);
        return value;
    }

    public static Expression Access(Expression parameter, string path) =>
        Resolve(parameter.Type, path).Aggregate(parameter, (value, property) => Expression.Property(value, property));

    public static string Format(object? value) => value switch
    {
        null => "",
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime date => date.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
        bool boolean => boolean ? "true" : "false",
        IFormattable formatted => formatted.ToString(null, CultureInfo.InvariantCulture) ?? "",
        _ => value.ToString() ?? ""
    };

    public static object? Convert(string value, Type destination)
    {
        var type = Nullable.GetUnderlyingType(destination) ?? destination;
        if (value.Length == 0 && Nullable.GetUnderlyingType(destination) is not null) return null;
        if (type == typeof(string)) return value;
        if (type == typeof(bool)) return value switch { "true" or "1" or "on" => true, "false" or "0" or "" => false, _ => throw new FormatException() };
        if (type == typeof(Guid)) return Guid.Parse(value);
        if (type == typeof(DateOnly)) return DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (type == typeof(DateTime)) return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        if (type == typeof(DateTimeOffset)) return DateTimeOffset.Parse(value, CultureInfo.InvariantCulture);
        if (type.IsEnum)
        {
            var parsed = Enum.Parse(type, value);
            return Enum.IsDefined(type, parsed) ? parsed : throw new FormatException();
        }
        return System.Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
    }

    public static Query<T> WhereEquals<T>(Query<T> query, string path, object? value) where T : Model<T>, new()
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = Access(parameter, path);
        var constant = value is null ? Expression.Constant(null, member.Type) : (Expression)Expression.Convert(Expression.Constant(value), member.Type);
        return query.Where(Expression.Lambda<Func<T, bool>>(Expression.Equal(member, constant), parameter));
    }
}
