using System.Text.Json;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace DotBlaze.Panel.Live;

public abstract class PanelFormComponent : LiveComponent
{
    public Dictionary<string, object?> Data { get; set; } = [];
    public Dictionary<string, LiveFile?> Uploads { get; set; } = [];
    public Dictionary<string, List<Dictionary<string, string>>> RepeaterData { get; set; } = [];
    protected abstract Task<Resource> FormResource();
    public override Task Updating(string property, object? value)
    {
        if (value is null && (property == nameof(Data) || property == nameof(Uploads) || property == nameof(RepeaterData))) throw new LiveException("Form state cannot be null.");
        if (value is Dictionary<string, object?> data) _ = ResourcePageComponent.Strings(data);
        if (value is Dictionary<string, List<Dictionary<string, string>>> repeaters && repeaters.Values.Any(rows => rows is null || rows.Count > 1000 || rows.Any(row => row is null || row.Values.Any(v => v is null))))
            throw new LiveException("Invalid repeater state.");
        return Task.CompletedTask;
    }
    protected void Fill(ResourceForm form, Resource resource)
    {
        Data = resource.Fields.ToDictionary(f => f.Name, f => f.InputType == "checkbox"
            ? (object?)(form.Values.GetValueOrDefault(f.Name) == "true") : form.Values.GetValueOrDefault(f.Name, f.DefaultValue));
        Uploads = resource.Fields.OfType<FileUpload>().ToDictionary(f => f.Name, _ => (LiveFile?)null);
        RepeaterData = resource.Fields.OfType<Repeater>().ToDictionary(f => f.Name, f => Repeater.ReadItems(form.Values.GetValueOrDefault(f.Name, f.DefaultValue)));
    }
    protected Dictionary<string, string> Values()
    {
        var values = ResourcePageComponent.Strings(Data);
        if (RepeaterData is null || Uploads is null) throw new LiveException("Form state cannot be null.");
        foreach (var (name, rows) in RepeaterData) values[name] = JsonSerializer.Serialize(rows);
        return values;
    }
    protected IFormCollection FormInput() => new FormCollection(Values().ToDictionary(p => p.Key, p => new StringValues(p.Value)));
    public async Task ModifyRepeater(string name, string operation, int index = 0, int position = 0)
    {
        var resource = await FormResource();
        var field = resource.Fields.OfType<Repeater>().SingleOrDefault(f => f.Name == name && !f.IsDisabled && f.IsVisible(Values())) ?? throw new AuthorizationException();
        if (!RepeaterData.TryGetValue(name, out var rows) || rows is null) throw new LiveException("Invalid repeater state.");
        if (operation == "add")
        {
            if (rows.Count >= field.MaximumItems) { AddError("Data." + name, "Maximum number of items reached."); return; }
            rows.Add(field.NewItem()); return;
        }
        if (index < 0 || index >= rows.Count) throw new LiveException("Invalid item index.");
        switch (operation)
        {
            case "delete" when rows.Count > field.MinimumItems: rows.RemoveAt(index); break;
            case "clone" when field.IsCloneable && rows.Count < field.MaximumItems: rows.Insert(index + 1, new(rows[index])); break;
            case "move" when field.IsReorderable && position >= 0 && position < rows.Count:
                var item = rows[index]; rows.RemoveAt(index); rows.Insert(position, item); break;
            default: throw new LiveException("This repeater action is unavailable.");
        }
    }
    public async Task RemoveUpload(string name)
    {
        var resource = await FormResource();
        if (!resource.Fields.OfType<FileUpload>().Any(f => f.Name == name && !f.IsDisabled && f.IsVisible(Values()))) throw new AuthorizationException();
        Uploads[name] = null; Data[name] = "";
    }
}
