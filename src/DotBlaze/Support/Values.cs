using System.ComponentModel;
using System.Text.Json;

namespace DotBlaze.Support;

internal static class Values
{
    public static object? To(object? value, Type target)
    {
        if (value is null) return null;
        var type = Nullable.GetUnderlyingType(target) ?? target;
        if (type.IsInstanceOfType(value)) return value;
        if (value is string s && s.Length == 0 && Nullable.GetUnderlyingType(target) is not null) return null;
        if (value is JsonElement json) return json.Deserialize(target);
        var converter = TypeDescriptor.GetConverter(type);
        return converter.CanConvertFrom(value.GetType())
            ? converter.ConvertFrom(null, System.Globalization.CultureInfo.InvariantCulture, value)
            : Convert.ChangeType(value, type, System.Globalization.CultureInfo.InvariantCulture);
    }
}
