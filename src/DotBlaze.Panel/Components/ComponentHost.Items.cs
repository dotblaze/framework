using System.Text.Json;
using DotBlaze.Forms.Components;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    internal static string ItemKey(string path) => path.Replace('.', '_');

    internal void PrepareItems(string path, IEnumerable<DotBlaze.Schemas.Component> schema, Dictionary<string, string> values)
    {
        foreach (var field in DotBlaze.Schemas.Schema.Make().Components(schema.ToArray()).Flatten().OfType<IItemsField>())
        {
            var key = ItemKey(path + "." + field.Name);
            var rows = field.ReadRows(values.GetValueOrDefault(field.Name, field.DefaultValue));
            State.Items[key] = rows;
            for (var i = 0; i < rows.Count; i++) PrepareItems("Components.Items." + key + "." + i, field.SchemaFor(rows[i]), rows[i]);
        }
    }
    internal void AssembleItems(string path, IEnumerable<DotBlaze.Schemas.Component> schema, Dictionary<string, string> values)
    {
        foreach (var field in DotBlaze.Schemas.Schema.Make().Components(schema.ToArray()).Flatten().OfType<IItemsField>())
        {
            var key = ItemKey(path + "." + field.Name);
            if (!State.Items.TryGetValue(key, out var rows)) continue;
            for (var i = 0; i < rows.Count; i++) AssembleItems("Components.Items." + key + "." + i, field.SchemaFor(rows[i]), rows[i]);
            values[field.Name] = field.WriteRows(rows);
        }
    }
    internal (IItemsField Field, List<Dictionary<string, string>> Rows) Item(string key, bool editable = true)
    {
        foreach (var (name, form) in Forms)
        {
            var result = FindItem(FormPath(name), form.Schema.Items, State.Forms[name], key, editable);
            if (result is { } found) return found;
        }
        throw new AuthorizationException();
    }
    (IItemsField, List<Dictionary<string, string>>)? FindItem(string path, IEnumerable<DotBlaze.Schemas.Component> schema, Dictionary<string, string> values, string target, bool editable)
    {
        foreach (var field in (editable ? DotBlaze.Schemas.Schema.Make().Components(schema.ToArray()).Visible(values) : DotBlaze.Schemas.Schema.Make().Components(schema.ToArray()).Flatten()).OfType<IItemsField>().Where(f => !editable || !f.IsDisabled))
        {
            var key = ItemKey(path + "." + field.Name);
            var rows = State.Items[key];
            if (key == target) return (field, rows);
            for (var i = 0; i < rows.Count; i++)
                if (FindItem("Components.Items." + key + "." + i, field.SchemaFor(rows[i]), rows[i], target, editable) is { } nested) return nested;
        }
        return null;
    }
    void ModifyItems(string key, string operation, int index, int position, string? block)
    {
        foreach (var (name, form) in Forms) AssembleItems(FormPath(name), form.Schema.Items, State.Forms[name]);
        var (field, rows) = Item(key);
        if (operation == "add")
        {
            if (!field.IsAddable || rows.Count >= field.MaximumItems) throw new LiveException("Maximum number of items reached.");
            if (field is Builder builder && builder.FindBlock(block) is null) throw new LiveException("Unknown block.");
            rows.Add(field.NewItem(block));
        }
        else
        {
            if (index < 0 || index >= rows.Count) throw new LiveException("Invalid item index.");
            switch (operation)
            {
                case "delete" when field.IsDeletable && rows.Count > field.MinimumItems: rows.RemoveAt(index); break;
                case "clone" when field.IsCloneable && rows.Count < field.MaximumItems:
                    var copy = new Dictionary<string, string>(rows[index]); copy.Remove("__key"); rows.Insert(index + 1, copy); break;
                case "move" when field.IsReorderable && position >= 0 && position < rows.Count:
                    var row = rows[index]; rows.RemoveAt(index); rows.Insert(position, row); break;
                default: throw new LiveException("This item action is unavailable.");
            }
        }
        // Reindex nested state from the assembled row data after structural changes.
        foreach (var child in State.Items.Keys.Where(k => k.StartsWith(ItemKey("Components.Items." + key + "."), StringComparison.Ordinal)).ToArray()) State.Items.Remove(child);
        for (var i = 0; i < rows.Count; i++) PrepareItems("Components.Items." + key + "." + i, field.SchemaFor(rows[i]), rows[i]);
        foreach (var (name, form) in Forms) AssembleItems(FormPath(name), form.Schema.Items, State.Forms[name]);
    }
}
