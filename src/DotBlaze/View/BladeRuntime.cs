using System.Collections;
using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using DotBlaze.Build;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewEngines;
using Microsoft.Extensions.Hosting;

namespace DotBlaze;

/// <summary>The <c>Loop</c> variable inside a Blade <c>@foreach</c> / <c>@forelse</c>, like Blade's <c>$loop</c>.</summary>
public sealed class BladeLoop
{
    internal BladeLoop(int count, BladeLoop? parent)
    {
        Count = count;
        Parent = parent;
        Depth = parent == null ? 1 : parent.Depth + 1;
    }

    /// <summary>Zero-based index of the current iteration.</summary>
    public int Index { get; private set; } = -1;
    /// <summary>One-based number of the current iteration.</summary>
    public int Iteration => Index + 1;
    /// <summary>Iterations left after this one.</summary>
    public int Remaining => Count - Iteration;
    public int Count { get; }
    public bool First => Index == 0;
    public bool Last => Index == Count - 1;
    public bool Even => Iteration % 2 == 0;
    public bool Odd => Iteration % 2 == 1;
    /// <summary>Nesting level: 1 for the outer loop.</summary>
    public int Depth { get; }
    /// <summary>The enclosing loop's variable, or null.</summary>
    public BladeLoop? Parent { get; }

    internal void Advance() => Index++;
}

/// <summary>
/// Runtime support for Blade views (.blade.html), reached through <c>DotBlazePage.Blade</c>. The generated Razor calls
/// these members; templates do not need to.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class BladeRuntime
{
    const string StacksKey = "DotBlaze.Blade.Stacks";
    const string OnceKey = "DotBlaze.Blade.Once";

    readonly RazorPage page;
    readonly Func<string, string?> error;
    readonly Action<TextWriter> pushWriter;
    readonly Func<TextWriter> popWriter;
    readonly Stack<BladeLoop> loops = new();
    readonly Stack<StringWriter> pushes = new();

    internal BladeRuntime(RazorPage page, Func<string, string?> error, Action<TextWriter> pushWriter, Func<TextWriter> popWriter)
    {
        this.page = page;
        this.error = error;
        this.pushWriter = pushWriter;
        this.popWriter = popWriter;
    }

    HttpContext Http => page.ViewContext.HttpContext;

    LiveIslandRenderer Islands => page.ViewContext.ViewData.Model is LiveComponent component
        ? component.State.IslandRenderer ?? throw new InvalidOperationException("@island needs a Live render.")
        : throw new InvalidOperationException("@island can only be used in a Live component view.");

    public bool IslandRequest => Islands.Targeted;

    public void RegisterIsland(string id, string? parent, Func<Task> body, Func<Task>? placeholder,
        string? name = null, bool lazy = false, bool defer = false, bool skip = false, bool always = false) =>
        Islands.Register(id, parent, name, lazy, defer, skip, always, () => CaptureIsland(body),
            placeholder is null ? null : () => CaptureIsland(placeholder));

    async Task<string> CaptureIsland(Func<Task> render)
    {
        using var writer = new StringWriter();
        pushWriter(writer);
        try { await render(); return writer.ToString(); }
        finally { popWriter(); }
    }

    public async Task RenderIsland(string id) => page.Write(new HtmlString(await Islands.Render(id)));
    public Task RenderIslands() => Islands.RenderTargets();

    /// <summary>The innermost running loop, or null outside loops.</summary>
    public BladeLoop? Loop => loops.Count > 0 ? loops.Peek() : null;

    /// <summary>Iterate <paramref name="items"/> while keeping <see cref="Loop"/> up to date. Null is an empty list.</summary>
    public IEnumerable<T> Each<T>(IEnumerable<T>? items)
    {
        if (items == null) yield break;
        if (!items.TryGetNonEnumeratedCount(out var count))
        {
            items = items.ToList();
            count = ((List<T>)items).Count;
        }

        var loop = new BladeLoop(count, Loop);
        loops.Push(loop);
        try
        {
            foreach (var item in items)
            {
                loop.Advance();
                yield return item;
            }
        }
        finally
        {
            loops.Pop();
        }
    }

    /// <summary>@empty(value): null, an empty string, false, or an empty collection.</summary>
    public bool IsEmpty(object? value) => value switch
    {
        null => true,
        string s => s.Length == 0,
        bool b => !b,
        ICollection c => c.Count == 0,
        IEnumerable e => !e.GetEnumerator().MoveNext(),
        _ => false,
    };

    /// <summary>@error("field"): the field's first error message, as zero or one item.</summary>
    public IEnumerable<string> ErrorFor(string field) => error(field) is { } message ? [message] : [];

    /// <summary>@env("local", "staging"): is the app running in one of these environments? "local" also matches Development.</summary>
    public bool Env(params string[] names)
    {
        var current = Http.RequestServices.GetRequiredService<IHostEnvironment>().EnvironmentName;
        return names.Any(n => string.Equals(n, current, StringComparison.OrdinalIgnoreCase)
                              || (string.Equals(n, "local", StringComparison.OrdinalIgnoreCase) && current == Environments.Development));
    }

    /// <summary>{!! value !!}: unescaped output.</summary>
    public IHtmlContent Raw(object? value) => value as IHtmlContent ?? new HtmlString(value?.ToString());

    /// <summary>@json(value): JSON that is safe inside a script tag.</summary>
    public IHtmlContent Json(object? value) => new HtmlString(JsonSerializer.Serialize(value));

    /// <summary>
    /// @class("p-4", ("font-bold", isActive)): the strings, and the names whose condition is true. A dictionary of
    /// name → bool works as well.
    /// </summary>
    public string Class(params object?[] items) => string.Join(" ", Names(items));

    /// <summary>@style("color: red", ("font-weight: bold", isActive)): like @class, for inline styles.</summary>
    public string Style(params object?[] items) =>
        string.Concat(Names(items).Select(s => s.TrimEnd().TrimEnd(';') + "; ")).TrimEnd();

    static IEnumerable<string> Names(IEnumerable<object?> items)
    {
        foreach (var item in items)
        {
            switch (item)
            {
                case null: break;
                case string s when s.Trim().Length > 0: yield return s.Trim(); break;
                case string: break;
                case ValueTuple<string, bool> t: if (t.Item2) yield return t.Item1; break;
                case IEnumerable<KeyValuePair<string, bool>> map:
                    foreach (var (name, on) in map) if (on) yield return name;
                    break;
                case IEnumerable<object?> nested:
                    foreach (var name in Names(nested)) yield return name;
                    break;
                default: yield return item.ToString()!; break;
            }
        }
    }

    /// <summary>A Blade view name ("layouts.app") as a Razor view name ("layouts/app").</summary>
    public static string ViewName(string name) => BladeCompiler.BladeViewName(name);

    /// <summary>@includeIf("view"): render the partial only if it exists.</summary>
    public async Task<IHtmlContent> IncludeIf(IHtmlHelper html, string view, object? model = null)
    {
        var engine = Http.RequestServices.GetRequiredService<ICompositeViewEngine>();
        var found = view.StartsWith('/') || view.StartsWith("~/")
            ? engine.GetView(page.ViewContext.ExecutingFilePath, view, isMainPage: false)
            : engine.FindView(page.ViewContext, view, isMainPage: false);
        if (!found.Success) return HtmlString.Empty;
        return model == null ? await html.PartialAsync(view) : await html.PartialAsync(view, model);
    }

    /// <summary>Does the child view define this section? (Only meaningful in a layout.)</summary>
    public bool HasSection(string name) => page.PreviousSectionWriters?.ContainsKey(name) == true;

    /// <summary>
    /// @yield("name", "default"): the child's section, or the default (HTML-encoded unless it is HTML content).
    /// @yield("content") renders the body of a child view that has no content section, such as a Razor view.
    /// </summary>
    public async Task<IHtmlContent> Yield(string name, object? fallback = null)
    {
        if (HasSection(name)) return await page.RenderSectionAsync(name, required: false) ?? HtmlString.Empty;
        // A Razor view (no sections) using a Blade layout: its body is the content.
        if (name == "content" && page.BodyContent != null)
        {
            page.IgnoreBody();
            return page.BodyContent;
        }
        return fallback switch
        {
            null => HtmlString.Empty,
            IHtmlContent html => html,
            _ => new HtmlString(HtmlEncoder.Default.Encode(fallback.ToString() ?? "")),
        };
    }

    /// <summary>
    /// End of a Blade layout: like Blade, ignore content outside sections and sections the layout did not yield
    /// (Razor would throw for both).
    /// </summary>
    public void AsLayout()
    {
        if (page.PreviousSectionWriters == null) return;
        page.IgnoreBody();
        foreach (var name in page.PreviousSectionWriters.Keys) page.IgnoreSection(name);
    }

    /// <summary>Start capturing output for @push / @prepend.</summary>
    public void BeginPush()
    {
        var writer = new StringWriter();
        pushes.Push(writer);
        pushWriter(writer);
    }

    /// <summary>Stop capturing and add the output to the named stack.</summary>
    public void EndPush(string stack, bool prepend = false)
    {
        popWriter();
        var content = new HtmlString(pushes.Pop().ToString());
        var stacks = Stacks();
        if (!stacks.TryGetValue(stack, out var list)) stacks[stack] = list = [];
        if (prepend) list.Insert(0, content);
        else list.Add(content);
    }

    /// <summary>@stack("name"): everything pushed so far (child views and partials render before their layout).</summary>
    public IHtmlContent Stack(string stack)
    {
        var builder = new HtmlContentBuilder();
        if (Stacks().TryGetValue(stack, out var list))
            foreach (var content in list) builder.AppendHtml(content);
        return builder;
    }

    Dictionary<string, List<IHtmlContent>> Stacks()
    {
        if (Http.Items[StacksKey] is not Dictionary<string, List<IHtmlContent>> stacks)
            Http.Items[StacksKey] = stacks = [];
        return stacks;
    }

    /// <summary>@once: true the first time a block is reached during this request.</summary>
    public bool Once(string key)
    {
        if (Http.Items[OnceKey] is not HashSet<string> seen) Http.Items[OnceKey] = seen = [];
        return seen.Add(key);
    }
}
