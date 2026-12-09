namespace DotBlaze;

/// <summary>
/// What a live component renders, returned from <see cref="LiveComponent.Render"/>: a view file
/// (<c>ViewFile("live.counter")</c>) or an inline template (<c>Html("""&lt;div&gt;{{ Count }}&lt;/div&gt;""")</c>).
/// </summary>
public sealed class LiveView
{
    LiveView(string? name, string? template)
    {
        Name = name;
        Template = template;
    }

    /// <summary>The view to render, as Razor finds it (e.g. "live/counter"), or null for an inline template.</summary>
    public string? Name { get; }

    /// <summary>The inline template, or null for a view file.</summary>
    public string? Template { get; }

    internal static LiveView File(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return new(BladeRuntime.ViewName(name), null);
    }

    internal static LiveView Inline(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return new(null, template);
    }
}
