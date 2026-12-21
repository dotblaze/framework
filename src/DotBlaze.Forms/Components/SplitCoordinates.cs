using DotBlaze.Schemas;

namespace DotBlaze.Forms.Components;

/// <summary>Split-coordinate maps only write declared, visible, editable sibling fields.</summary>
public static class SplitCoordinates
{
    public static bool IsSplit(Field field) => field is IPointMapField map && (map.LatitudeFieldName is not null || map.LongitudeFieldName is not null);

    public static void Hydrate(IEnumerable<Field> fields, Dictionary<string, string> values, bool missingOnly = false)
    {
        foreach (var field in fields.Where(IsSplit).Where(f => !missingOnly || !values.ContainsKey(f.Name)))
            values[field.Name] = ((IPointMapField)field).ReadSplitState(values);
    }

    public static void Apply(Schemas.Schema schema, Dictionary<string, string> values)
    {
        var editable = schema.Visible(values).OfType<Field>().Where(f => !f.IsDisabled && !f.IsReadOnly).ToDictionary(f => f.Name);
        foreach (var field in editable.Values.Where(IsSplit))
        {
            var map = (IPointMapField)field;
            if (map.LatitudeFieldName is null || map.LongitudeFieldName is null)
                throw new InvalidOperationException("Configure both LatitudeField and LongitudeField.");
            if (!editable.ContainsKey(map.LatitudeFieldName) || !editable.ContainsKey(map.LongitudeFieldName)) continue;
            var value = values.GetValueOrDefault(field.Name, field.DefaultValue);
            if (field.Validate(value, values) is null) map.WriteSplitState(values, value);
        }
    }
}
