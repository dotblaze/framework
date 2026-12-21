using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace DotBlaze.Panel.Live;

public abstract partial class PanelFormComponent : LiveComponent
{
    public Dictionary<string, object?> Data { get; set; } = [];
    public Dictionary<string, List<LiveFile>> MultipleUploads { get; set; } = [];
    public Dictionary<string, LiveFile?> Uploads { get; set; } = [];
    public Dictionary<string, List<Dictionary<string, string>>> RepeaterData { get; set; } = [];
    protected abstract Task<Resource> FormResource();
    public override Task Updating(string property, object? value)
    {
        if (value is null && (property == nameof(Data) || property == nameof(MultipleUploads) || property == nameof(Uploads) || property == nameof(RepeaterData))) throw new LiveException("Form state cannot be null.");
        if (value is Dictionary<string, object?> data) _ = ResourcePageComponent.Strings(data);
        if (value is Dictionary<string, List<Dictionary<string, string>>> repeaters && repeaters.Values.Any(rows => rows is null || rows.Count > 1000 || rows.Any(row => row is null || row.Values.Any(v => v is null))))
            throw new LiveException("Invalid repeater state.");
        return Task.CompletedTask;
    }
    protected void Fill(ResourceForm form, Resource resource)
    {
        Data = resource.Fields.ToDictionary(f => f.Name, f => f.InputType == "checkbox"
            ? (object?)(form.Values.GetValueOrDefault(f.Name) == "true") : form.Values.GetValueOrDefault(f.Name, f.DefaultValue));
        MultipleUploads = resource.Fields.OfType<FileUpload>().Where(f => f.IsMultiple).ToDictionary(f => f.Name, _ => new List<LiveFile>());
        Uploads = resource.Fields.OfType<FileUpload>().ToDictionary(f => f.Name, _ => (LiveFile?)null);
        RepeaterData.Clear();
        foreach (var field in resource.Fields.OfType<IItemsField>()) Expand(field.Name, field.ReadRows(form.Values.GetValueOrDefault(field.Name, field.DefaultValue)), field);
    }
    protected Dictionary<string, string> Values()
    {
        var values = ResourcePageComponent.Strings(Data);
        if (RepeaterData is null || Uploads is null) throw new LiveException("Form state cannot be null.");
        foreach (var name in RepeaterData.Keys.Where(n => !n.Contains("__"))) values[name] = ItemsState.Write(Assemble(name));
        return values;
    }
    protected IFormCollection FormInput() => new FormCollection(Values().ToDictionary(p => p.Key, p => new StringValues(p.Value)));
    public async Task ModifyRepeater(string name, string operation, int index = 0, int position = 0, string? block = null)
    {
        var resource = await FormResource();
        var parts = name.Split("__");
        var field = resource.Fields.OfType<IItemsField>().SingleOrDefault(f => f.Name == parts[0] && !f.IsDisabled && f.IsVisible(Values())) ?? throw new AuthorizationException();
        var rootRows = Assemble(parts[0]);
        var rowsAtPath = rootRows;
        for (var p = 1; p < parts.Length; p += 2)
        {
            if (p + 1 >= parts.Length || !int.TryParse(parts[p], out var rowIndex) || rowIndex < 0 || rowIndex >= rowsAtPath.Count) throw new LiveException("Invalid repeater path.");
            var row = rowsAtPath[rowIndex];
            field = field.FieldsFor(row).OfType<IItemsField>().SingleOrDefault(f => f.Name == parts[p + 1] && !f.IsDisabled && f.IsVisible(row)) ?? throw new AuthorizationException();
            rowsAtPath = field.ReadRows(row.GetValueOrDefault(field.Name, field.DefaultValue));
        }
        if (!RepeaterData.TryGetValue(name, out var rows) || rows is null) throw new LiveException("Invalid repeater state.");
        rows = Assemble(name);
        if (operation == "add")
        {
            if (rows.Count >= field.MaximumItems || !field.IsAddable) { AddError("Data." + name, "Maximum number of items reached."); return; }
            if (field is Builder builder && builder.FindBlock(block) is null) throw new LiveException("Unknown block.");
            rows.Add(field.NewItem(block)); Expand(name, rows, field); return;
        }
        if (index < 0 || index >= rows.Count) throw new LiveException("Invalid item index.");
        switch (operation)
        {
            case "delete" when field.IsDeletable && rows.Count > field.MinimumItems: rows.RemoveAt(index); break;
            case "clone" when field.IsCloneable && rows.Count < field.MaximumItems: rows.Insert(index + 1, CloneRow(rows[index], field)); break;
            case "move" when field.IsReorderable && position >= 0 && position < rows.Count:
                var item = rows[index]; rows.RemoveAt(index); rows.Insert(position, item); break;
            default: throw new LiveException("This repeater action is unavailable.");
        }
        Expand(name, rows, field);
    }
    static Dictionary<string, string> CloneRow(Dictionary<string, string> row, IItemsField field)
    {
        var copy = new Dictionary<string, string>(row); copy.Remove("__key");
        foreach (var nested in field.FieldsFor(row).OfType<IItemsField>())
            copy[nested.Name] = nested.WriteRows(nested.ReadRows(copy.GetValueOrDefault(nested.Name, nested.DefaultValue)).Select(r => CloneRow(r, nested)));
        return copy;
    }
    List<Dictionary<string, string>> Assemble(string name)
    {
        var rows = RepeaterData[name].Select(row => new Dictionary<string, string>(row)).ToList();
        for (var i = 0; i < rows.Count; i++)
            foreach (var key in rows[i].Keys.ToArray())
                if (RepeaterData.ContainsKey($"{name}__{i}__{key}")) rows[i][key] = ItemsState.Write(Assemble($"{name}__{i}__{key}"));
        return rows;
    }
    void Expand(string name, List<Dictionary<string, string>> rows, IItemsField field)
    {
        foreach (var key in RepeaterData.Keys.Where(k => k.StartsWith(name + "__", StringComparison.Ordinal)).ToArray()) RepeaterData.Remove(key);
        RepeaterData[name] = rows;
        for (var i = 0; i < rows.Count; i++)
            foreach (var child in field.FieldsFor(rows[i]).OfType<IItemsField>())
                Expand($"{name}__{i}__{child.Name}", child.ReadRows(rows[i].GetValueOrDefault(child.Name, child.DefaultValue)), child);
    }
    public async Task RemoveUpload(string name, int index = -1)
    {
        var resource = await FormResource();
        if (!resource.Fields.OfType<FileUpload>().Any(f => f.Name == name && !f.IsDisabled && f.IsVisible(Values()))) throw new AuthorizationException();
        var field = resource.Fields.OfType<FileUpload>().Single(f => f.Name == name);
        if (!field.IsDeletable) throw new AuthorizationException();
        if (field.IsMultiple && index >= 0)
        {
            var paths = field.Paths(Values()[name]);
            if (index >= paths.Count) throw new LiveException("Invalid file index.");
            paths.RemoveAt(index); Data[name] = JsonSerializer.Serialize(paths);
        }
        else { Uploads[name] = null; MultipleUploads[name] = []; Data[name] = field.IsMultiple ? "[]" : ""; }
    }
}
