using DotBlaze.Forms.Components;
using DotBlaze.Schemas;

namespace DotBlaze.Panel;

/// <summary>Split-coordinate maps only write declared, visible, editable sibling fields.</summary>
public static class MapFormState
{
    public static bool IsSplit(Field field) => SplitCoordinates.IsSplit(field);
    public static void Hydrate(IEnumerable<Field> fields, Dictionary<string, string> values) => SplitCoordinates.Hydrate(fields, values);
    public static void Apply(Schemas.Schema schema, Dictionary<string, string> values) => SplitCoordinates.Apply(schema, values);
}
