using System.Text.Json;
using DotBlaze.Forms.Components;

namespace DotBlaze.Panel.Live;

// Form field operations beyond the repeater: reordering stored files of a multiple file upload.
public abstract partial class PanelFormComponent
{
    /// <summary>Moves a stored file of a reorderable multiple upload from one position to another.</summary>
    public async Task ReorderUpload(string name, int from, int to)
    {
        var resource = await FormResource();
        var field = resource.Fields.OfType<FileUpload>().SingleOrDefault(f => f.Name == name && f.IsMultiple && f.IsReorderable && !f.IsDisabled && f.IsVisible(Values()))
            ?? throw new AuthorizationException();
        List<string> paths;
        try { paths = field.Paths(Values().GetValueOrDefault(name, "[]")); }
        catch (Exception e) when (e is JsonException or FormatException) { throw new LiveException("Invalid file list."); }
        if (from < 0 || to < 0 || from >= paths.Count || to >= paths.Count) throw new LiveException("Invalid file index.");
        var path = paths[from]; paths.RemoveAt(from); paths.Insert(to, path);
        Data[name] = JsonSerializer.Serialize(paths);
    }
}
