using FluentValidation;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace DotBlaze;

/// <summary>Stable package-qualified identity, for example panel::resource-page.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class LiveNameAttribute : Attribute
{
    public string Name { get; }
    public LiveNameAttribute(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z][a-z0-9-]*(::[a-z][a-z0-9-]*)?$"))
            throw new ArgumentException("Use a kebab-case name, optionally qualified by package::.");
        Name = name;
    }
}

/// <summary>
/// A Livewire-style component: public properties are its state, public methods are actions the browser can call.
/// The view is resources/views/live/{name}.blade.html (name = kebab-case class name) with the component as its model;
/// override <see cref="Render"/> to choose another view or an inline template. A .blade.html file directly in
/// resources/views/live that starts with an <c>@code { ... }</c> block is a single file component: the build generates its class.
/// State travels with each request in a signed snapshot; nothing is kept on the server between requests.
/// </summary>
public abstract class LiveComponent
{
    internal LiveState State { get; } = new();
    readonly LiveComputed computed = new();

    /// <summary>Memoize a computed value (including a Task) for this component request, keyed by the calling member.</summary>
    protected T Computed<T>(Func<T> factory, [System.Runtime.CompilerServices.CallerMemberName] string key = "") => computed.Get(factory, key);

    /// <summary>Invalidate named computations, or all computations when no names are supplied.</summary>
    protected void ForgetComputed(params string[] names) => computed.Forget(names);

    /// <summary>The component's id on the page.</summary>
    public string Id => State.Id;

    /// <summary>The component name, e.g. "contact-form" for ContactForm.</summary>
    public string Name => LiveRegistry.NameOf(GetType());

    /// <summary>The Razor view to render (default "live/{name}").</summary>
    public virtual string View => "live/" + Name;

    /// <summary>
    /// What to render: by default the view named by <see cref="View"/>. Return <see cref="ViewFile"/> for another view
    /// or <see cref="Html"/> for an inline template.
    /// </summary>
    public virtual LiveView Render() => LiveView.File(View);

    /// <summary>A view file, in Blade's dot notation (<c>"live.counter"</c>) or as a path (<c>"/Views/Panel/Live.blade.html"</c>).</summary>
    protected static LiveView ViewFile(string name) => LiveView.File(name);

    /// <summary>
    /// An inline template, rendered with the <see cref="BladeTemplate"/> sandbox with the component as its data:
    /// <c>{{ Count }}</c>, <c>@if</c>, <c>@foreach</c> and filters work, and live:* attributes are plain markup. Method
    /// calls, child components and Razor helpers do not; use <see cref="ViewFile"/> or a single file component for those.
    /// </summary>
    protected static LiveView Html(string template) => LiveView.Inline(template);

    /// <summary>CSS scoped to this component instance using native @scope; use :scope to select the root.</summary>
    public virtual string Styles => "";

    // ---- lifecycle hooks (Livewire's) ----

    /// <summary>Once, when the component is first rendered; parameters passed to Live.Render are already set.</summary>
    public virtual Task Mount() => Task.CompletedTask;
    /// <summary>At the start of every request (first render and updates).</summary>
    public virtual Task Boot() => Task.CompletedTask;
    /// <summary>At the start of every update request, after the state is restored.</summary>
    public virtual Task Hydrate() => Task.CompletedTask;
    /// <summary>Before a property is updated from the browser. Also <c>Updating{Property}(value)</c> methods.</summary>
    public virtual Task Updating(string property, object? value) => Task.CompletedTask;
    /// <summary>After a property is updated from the browser. Also <c>Updated{Property}()</c> methods.</summary>
    public virtual Task Updated(string property) => Task.CompletedTask;
    /// <summary>Before every render.</summary>
    public virtual Task Rendering() => Task.CompletedTask;
    /// <summary>At the end of every request, before the state is serialized.</summary>
    public virtual Task Dehydrate() => Task.CompletedTask;

    /// <summary>HTML shown while a lazy component (<c>Live.Render&lt;T&gt;(lazy: true)</c>) loads. One root element.</summary>
    public virtual string Placeholder() => "<div></div>";

    // ---- validation errors ----

    public IReadOnlyDictionary<string, string[]> Errors => State.Errors;
    public string? Error(string field) => State.Errors.TryGetValue(Naming.Normalize(field), out var m) ? m.FirstOrDefault() : null;
    public bool HasError(string field) => State.Errors.ContainsKey(Naming.Normalize(field));
    public bool HasErrors() => State.Errors.Count > 0;

    /// <summary>Add an error by hand (e.g. "these credentials do not match").</summary>
    public void AddError(string field, string message) =>
        State.Errors[Naming.Normalize(field)] = [.. State.Errors.GetValueOrDefault(Naming.Normalize(field)) ?? [], message];

    public void ResetErrors(params string[] fields)
    {
        if (fields.Length == 0) State.Errors.Clear();
        else foreach (var f in fields) State.Errors.Remove(Naming.Normalize(f));
    }

    /// <summary>Download a small file after this action (up to 10 MiB). Use a regular endpoint for large files.</summary>
    protected void Download(byte[] content, string name, string contentType = "application/octet-stream")
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > 10 * 1024 * 1024) throw new ArgumentException("Live downloads are limited to 10 MiB. Use a download endpoint for larger files.", nameof(content));
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\']) >= 0 || name.Any(char.IsControl))
            throw new ArgumentException("A download needs a file name without a path or control characters.", nameof(name));
        if (!System.Net.Http.Headers.MediaTypeHeaderValue.TryParse(contentType, out _))
            throw new ArgumentException("Invalid download content type.", nameof(contentType));
        State.Download = new(name, contentType, Convert.ToBase64String(content));
    }

    /// <summary>Send an incremental update to live:stream="target". HTML must be trusted; text is the default.</summary>
    protected Task Stream(string target, string content, bool replace = false, bool html = false)
    {
        if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("A stream target is required.", nameof(target));
        return (State.Stream ?? throw new InvalidOperationException("Streaming is only available during a Live update."))
            (new(target, content, replace, html));
    }

    // ---- effects ----

    /// <summary>
    /// Dispatch an event: components with an <see cref="OnAttribute"/> method for it are called, and a browser
    /// event with that name is fired on window (listen with Alpine's <c>x-on:name.window</c>).
    /// </summary>
    protected void Dispatch(string name, object? data = null) => State.Dispatches.Add(new(name, data, null));

    /// <summary>Dispatch only to components of type <typeparamref name="T"/>.</summary>
    protected void DispatchTo<T>(string name, object? data = null) where T : LiveComponent =>
        State.Dispatches.Add(new(name, data, LiveRegistry.NameOf(typeof(T))));

    /// <summary>Dispatch only to this component.</summary>
    protected void DispatchSelf(string name, object? data = null) => State.Dispatches.Add(new(name, data, "@" + Id));

    /// <summary>Navigate the browser to <paramref name="url"/> after this request.</summary>
    protected void Redirect(string url) => State.Redirect = url;

    protected void RedirectRoute(string name, object? values = null) => State.Redirect = URL.Route(name, values, absolute: false);

    /// <summary>Flash data for the next page (read with TempData["key"]), e.g. before <see cref="Redirect"/>.</summary>
    protected void Flash(string key, object? value)
    {
        var context = Facade.Resolve<IHttpContextAccessor>().HttpContext ?? throw new InvalidOperationException("Flash needs an HTTP request.");
        var tempData = context.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context);
        tempData[key] = value is null or string or int or bool ? value : value.ToString();
        DotBlaze.Flash.Track(tempData, key);
        State.TempData = tempData;
    }

    /// <summary>Do not re-render after this request (the state is still updated).</summary>
    protected void SkipRender() => State.SkipRender = true;
}

/// <summary>A live component with validation rules, like a <see cref="FormRequest{TSelf}"/>.</summary>
public abstract class LiveComponent<TSelf> : LiveComponent where TSelf : LiveComponent<TSelf>
{
    public virtual void Rules(RuleSet<TSelf> rules) { }

    /// <summary>Validate every rule. On failure the errors are shown and the current action stops (like Livewire's validate()).</summary>
    protected Task Validate() => Validate(Rules);

    /// <summary>
    /// Validate inline rules instead of <see cref="Rules"/>: <c>await Validate(r =&gt; r.Field(x =&gt; x.Title).NotEmpty());</c>
    /// On failure the errors are shown and the current action stops.
    /// </summary>
    protected async Task Validate(Action<RuleSet<TSelf>> rules)
    {
        var result = await Validator.Validate((TSelf)this, rules ?? throw new ArgumentNullException(nameof(rules)));
        ResetErrors();
        Fail(result);
    }

    /// <summary>Validate the rules of one property (real-time validation in an Updated hook); other errors are kept.</summary>
    protected Task ValidateOnly(string property) => ValidateOnly(property, Rules);

    /// <summary>
    /// Validate one property against inline rules instead of <see cref="Rules"/>; other errors are kept:
    /// <c>public Task UpdatedTitle() =&gt; ValidateOnly(nameof(Title), r =&gt; r.Field(x =&gt; x.Title).NotEmpty());</c>
    /// </summary>
    protected async Task ValidateOnly(string property, Action<RuleSet<TSelf>> rules)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(property);
        var result = await Validator.Make(rules ?? throw new ArgumentNullException(nameof(rules)))
            .ValidateAsync((TSelf)this, o => o.IncludeProperties(property));
        ResetErrors(property);
        Fail(result);
    }

    void Fail(FluentValidation.Results.ValidationResult result)
    {
        if (result.IsValid) return;
        foreach (var e in result.Errors) AddError(e.PropertyName, e.ErrorMessage);
        throw new LiveValidationException();
    }
}

/// <summary>Thrown by Validate(): stops the action and renders the component with its errors.</summary>
public sealed class LiveValidationException() : Exception("The given data was invalid.");

/// <summary>The property cannot be changed from the browser (models are always locked).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class LockedAttribute : Attribute;

/// <summary>Keep a property in the URL query string. Defaults are omitted from the URL.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class UrlAttribute(string? name = null) : Attribute
{
    public string? Name => name;
    public bool History { get; set; }
}

/// <summary>Refresh this child property when its parent passes a different value. Browser writes are refused.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ReactiveAttribute : Attribute;

/// <summary>The child property bound to its parent's <c>live:model</c>. At most one per component.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ModelableAttribute : Attribute;

/// <summary>Call this method when the event is dispatched (by a component or by <c>Live.dispatch</c> in JavaScript).</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OnAttribute(string eventName) : Attribute
{
    public string Event => eventName;
}

internal sealed record LiveDownload(string Name, string ContentType, string Content);
internal sealed record LiveStreamFrame(string Target, string Content, bool Replace, bool Html);

internal sealed record LiveDispatch(string Name, object? Data, string? To);

/// <summary>Per-request bookkeeping of a component (not part of its public state).</summary>
internal sealed class LiveState
{
    public string Id { get; set; } = "";
    public Dictionary<string, string[]> Errors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, LiveChild> Children { get; set; } = [];
    public Dictionary<string, LiveIsland> Islands { get; set; } = [];
    public LiveIslandTarget? IslandTarget { get; set; }
    public LiveIslandRenderer? IslandRenderer { get; set; }
    public bool Lazy { get; set; }
    /// <summary>The page route's persistent middleware and passed Can checks, run again on every update.</summary>
    public System.Text.Json.Nodes.JsonObject? Route { get; set; }
    public List<LiveDispatch> Dispatches { get; } = [];
    public LiveDownload? Download { get; set; }
    public Func<LiveStreamFrame, Task>? Stream { get; set; }
    public List<LiveStreamFrame> Streams { get; } = [];
    public string? Redirect { get; set; }
    public bool SkipRender { get; set; }
    public ITempDataDictionary? TempData { get; set; }
    public System.Text.Json.Nodes.JsonObject UrlDefaults { get; set; } = new();
    public LiveModelBinding? Model { get; set; }
}

internal sealed record LiveChild(string Id, string Tag, string? Island = null);
internal sealed record LiveModelBinding(string Parent, string Property, string ChildProperty);
