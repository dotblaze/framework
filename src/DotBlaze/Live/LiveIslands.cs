using System.Net;

namespace DotBlaze;

internal sealed record LiveIsland(string? Name, string? Parent, bool Loaded);
internal sealed record LiveIslandTarget(string? Name = null, string? Id = null, string Mode = "replace");
internal sealed record LiveIslandPatch(string Id, string Html, string Mode);

/// <summary>Request-local render callbacks; only island identities and loading state enter the signed snapshot.</summary>
internal sealed class LiveIslandRenderer(LiveComponent component)
{
    sealed record Definition(string Id, string? Parent, string? Name, bool Lazy, bool Defer, bool Skip, bool Always,
        Func<Task<string>> Body, Func<Task<string>>? Placeholder);

    readonly Dictionary<string, Definition> definitions = [];
    readonly HashSet<string> rendered = [];
    public List<LiveIslandPatch> Patches { get; } = [];
    public bool Targeted => component.State.IslandTarget is not null;

    public void Register(string id, string? parent, string? name, bool lazy, bool defer, bool skip, bool always,
        Func<Task<string>> body, Func<Task<string>>? placeholder)
    {
        if (!definitions.TryAdd(id, new(id, parent, name, lazy, defer, skip, always, body, placeholder)))
            throw new InvalidOperationException("An island view cannot be included more than once. Put loops inside the island.");
    }

    public static void Validate(LiveState state, LiveIslandTarget target)
    {
        if (target.Mode is not ("replace" or "append" or "prepend") || (target.Id is null) == (target.Name is null)
            || !state.Islands.Any(i => target.Id is not null ? i.Key == target.Id : i.Value.Name == target.Name))
            throw new LiveException("Unknown island or invalid island render mode.");
        if (target.Mode != "replace")
        {
            var ids = state.Islands.Where(i => target.Id is not null ? i.Key == target.Id : i.Value.Name == target.Name).Select(i => i.Key).ToHashSet();
            if (state.Islands.Values.Any(i => i.Parent is not null && ids.Contains(i.Parent))
                || state.Children.Values.Any(c => c.Island is not null && ids.Contains(c.Island)))
                throw new LiveException("Append/prepend islands cannot contain nested islands or child components.");
        }
    }

    bool Selected(string id, string? name) => component.State.IslandTarget is { } target
        && (target.Id is not null ? target.Id == id : target.Name == name);

    public async Task<string> Render(string id)
    {
        var definition = definitions[id];
        var state = component.State;
        var exists = state.Islands.TryGetValue(id, out var previous);
        var selected = Selected(id, definition.Name);
        var load = selected || (!exists && !definition.Lazy && !definition.Defer && !definition.Skip)
            || (exists && definition.Always && previous!.Loaded);
        // shortcut: div boundaries require flow-content parents; use range morphing if table/select islands are needed.
        var attributes = $" live:island-id=\"{WebUtility.HtmlEncode(id)}\"";
        if (definition.Name is not null) attributes += $" live:island-name=\"{WebUtility.HtmlEncode(definition.Name)}\"";
        if (exists && !load) return $"<div{attributes} live:island-preserve></div>";

        state.Islands[id] = new(definition.Name, definition.Parent, load);
        string content;
        if (load)
        {
            rendered.Add(id);
            content = await LiveManager.RenderIslandBody(id, definition.Body);
        }
        else
        {
            content = definition.Placeholder is null ? "" : await definition.Placeholder();
            if (definition.Lazy || definition.Defer)
                attributes += $" live:island-load=\"{(definition.Defer ? "defer" : "lazy")}\"";
        }
        return $"<div{attributes}>{content}</div>";
    }

    public async Task RenderTargets()
    {
        var targets = definitions.Values.Where(d => Selected(d.Id, d.Name)).ToArray();
        if (targets.Length == 0) throw new LiveException("The requested island is not in this view.");
        // Ancestors go first: a nested target already rendered with its ancestor needs no second patch.
        foreach (var target in targets.OrderBy(d => Depth(d)))
        {
            if (rendered.Contains(target.Id)) continue;
            var loaded = component.State.Islands.GetValueOrDefault(target.Id)?.Loaded == true;
            var html = await Render(target.Id);
            LiveIslandRenderer.Validate(component.State, component.State.IslandTarget!);
            Patches.Add(new(target.Id, html, loaded ? component.State.IslandTarget!.Mode : "replace"));
        }
    }

    int Depth(Definition definition) => definition.Parent is { } parent && definitions.TryGetValue(parent, out var ancestor)
        ? 1 + Depth(ancestor) : 0;
}
