using System.Text.Json;
using DotBlaze.Forms.Components;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    /// <summary>Validate, store authorized uploads and persist. New files are removed when persistence fails.</summary>
    public async Task SaveForm(string name, Func<IReadOnlyDictionary<string, string>, Task> persist)
    {
        var form = Forms.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown form.");
        var values = new Dictionary<string, string>(await GetState(name));
        var stored = new List<(FileUpload Field, string Path)>();
        try
        {
            foreach (var upload in form.Schema.Visible(State.Forms[name]).OfType<FileUpload>().Where(f => !f.IsDisabled && f.IsDehydrated))
            {
                var paths = upload.Paths(values.GetValueOrDefault(upload.Name, upload.DefaultValue));
                if (!upload.IsMultiple && Pending(name, upload).Count > 0) paths.Clear();
                foreach (var file in Pending(name, upload)) { var path = await upload.Store(file); stored.Add((upload, path)); paths.Add(path); }
                values[upload.Name] = upload.IsMultiple ? JsonSerializer.Serialize(paths) : paths.FirstOrDefault() ?? "";
            }
            await persist(values);
        }
        catch
        {
            foreach (var (field, path) in stored) await Storage.Disk(field.DiskName).Delete(path);
            throw;
        }
        await Fill(name, values);
    }

    IReadOnlyList<LiveFile> Pending(string form, FileUpload field) => field.IsMultiple
        ? State.MultipleUploads.GetValueOrDefault(form)?.GetValueOrDefault(field.Name) ?? []
        : State.Uploads.GetValueOrDefault(form)?.GetValueOrDefault(field.Name) is { } file ? [file] : [];

    string? ValidateUpload(string form, FileUpload field, string value)
    {
        try
        {
            var paths = field.Paths(value);
            var original = field.Paths(State.Original[form].GetValueOrDefault(field.Name, field.DefaultValue));
            if (paths.Any(p => string.IsNullOrWhiteSpace(p) || !original.Contains(p)) || paths.Distinct().Count() != paths.Count) return "Upload a file; stored paths cannot be supplied.";
            var files = Pending(form, field);
            if (field.ValidateRetention(original, paths, files.Count) is { } retention) return retention;
            var total = !field.IsMultiple && files.Count > 0 ? files.Count : paths.Count + files.Count;
            if (field.ValidateCount(total) is { } countError) return countError;
            foreach (var file in files) if (field.ValidateFile(file) is { } error) return error;
            return null;
        }
        catch (Exception e) when (e is JsonException or FormatException) { return "Invalid file list."; }
    }
}
