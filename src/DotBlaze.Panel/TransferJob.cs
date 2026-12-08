using System.Text.Json;
using DotBlaze.Actions;
using DotBlaze.Actions.Exports;
using Microsoft.Extensions.Hosting;

namespace DotBlaze.Panel;

internal sealed record TransferRequest(string User, string Panel, string Page, string? Tenant, string Action,
    CsvData? Csv, Dictionary<string, string> Mapping, List<string> Columns, ExportFormat Format,
    string Search, string Sort, bool Descending, Dictionary<string, string> Filters)
{
    public Dictionary<string, string> Parents { get; init; } = [];
}
internal sealed record TransferResult(string Status, ExportFile? File = null);

/// <summary>Payload contains only a random reference; input and results stay in private application storage.</summary>
public sealed class TransferJob : Job, IShouldQueue
{
    public string TransferId { get; set; } = "";
    internal static string PathFor(string id, string suffix)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new AuthorizationException();
        return Path.Combine(Facade.Resolve<IHostEnvironment>().ContentRootPath, "storage", "framework", "panel-transfers", id + suffix);
    }
    internal static async Task Write<T>(string id, string suffix, T value)
    {
        var path = PathFor(id, suffix); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { await File.WriteAllTextAsync(temp, JsonSerializer.Serialize(value)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static async Task<T> Read<T>(string id, string suffix) => JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(PathFor(id, suffix)))!;
    internal static bool SameParents(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(p => right.TryGetValue(p.Key, out var value) && value == p.Value);
    internal static async Task<List<string>> ForCurrentUser(string panel, string page, string? tenant, IReadOnlyDictionary<string, string> parents)
    {
        var directory = Path.GetDirectoryName(PathFor(Guid.Empty.ToString("N"), ".request"))!;
        if (!Directory.Exists(directory)) return [];
        var result = new List<string>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.request").OrderByDescending(File.GetCreationTimeUtc))
        {
            var id = Path.GetFileNameWithoutExtension(path);
            var request = await Read<TransferRequest>(id, ".request");
            if (request.User == Auth.Id()?.ToString() && request.Panel == panel && request.Page == page && request.Tenant == tenant && SameParents(request.Parents, parents)) result.Add(id);
            if (result.Count == 20) break;
        }
        return result;
    }
    internal static async Task<Resource> Authorize(TransferRequest request)
    {
        if (Auth.Id()?.ToString() != request.User) throw new AuthorizationException();
        var runtime = Facade.Resolve<PanelRuntime>();
        runtime.SetParents(request.Parents);
        await runtime.Initialize(request.Panel, request.Tenant);
        var (_, resource, route, page) = await runtime.Resolve(request.Panel, request.Page);
        if (route.Operation != "list") throw new AuthorizationException();
        var action = Live.ResourcePageComponent.HeaderActionDefinitions(resource, route.Operation, page).SelectMany(a => a.Flatten()).SingleOrDefault(a => a.Name == request.Action && a.Kind is "import" or "export") ?? throw new AuthorizationException();
        if (action.HasAuthorization && !await action.Authorization(null)) throw new AuthorizationException();
        if (request.Action == "import" && !await resource.CanCreate()) throw new AuthorizationException();
        return resource;
    }
    public override async Task Handle()
    {
        // An interrupted import is never automatically replayed: some rows may already be committed.
        var claim = PathFor(TransferId, ".started");
        Directory.CreateDirectory(Path.GetDirectoryName(claim)!);
        try { using var stream = new FileStream(claim, FileMode.CreateNew); }
        catch (IOException) when (File.Exists(claim)) { return; }
        try
        {
            var request = await Read<TransferRequest>(TransferId, ".request");
            await Auth.RunAs(request.User, async () =>
            {
                var resource = await Authorize(request);
                var (_, _, _, page) = await Facade.Resolve<PanelRuntime>().Resolve(request.Panel, request.Page);
                var action = Live.ResourcePageComponent.HeaderActionDefinitions(resource, "list", page).SelectMany(a => a.Flatten()).Single(a => a.Name == request.Action);
                TransferResult result;
                if (action is ImportAction import && request.Csv is { } csv)
                {
                    var imported = await resource.Import(import, csv, request.Mapping);
                    var report = imported.Failures.Count == 0 ? null : TabularFile.Write("failed-import", ["Row", .. csv.Headers, "Import error"],
                        imported.Failures.Select(f => (IReadOnlyList<string>)new[] { f.Row.ToString() }.Concat(csv.Headers.Select(h => f.Data[h])).Append(f.Error).ToArray()), ExportFormat.Csv);
                    result = new($"Imported {imported.SuccessfulRows} rows; {imported.Failures.Count} failed.", report);
                }
                else if (action is ExportAction export)
                    result = new("Export ready.", await resource.Export(export, request.Columns, request.Format, request.Search, request.Sort, request.Descending, request.Filters));
                else throw new AuthorizationException();
                await Write(TransferId, ".result", result);
            });
        }
        catch { await Write(TransferId, ".result", new TransferResult("Transfer failed. Check the worker log before retrying; import rows may already have been saved.")); throw; }
    }
}
