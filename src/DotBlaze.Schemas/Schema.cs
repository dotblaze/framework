namespace DotBlaze.Schemas;

/// <summary>
/// The base of every schema component: form fields, infolist entries, layout components and custom components.
/// Common options (view, column span, visibility, extra classes) are set with the fluent methods in <see cref="ComponentExtensions"/>.
/// </summary>
public abstract class Component
{
    public string Name { get; protected init; } = "";
    public string LabelText { get; protected set; } = "";
    public Func<IReadOnlyDictionary<string, string>, bool> IsVisible { get; protected set; } = _ => true;
    public virtual IReadOnlyList<Component> Children => [];
    /// <summary>A Razor/Blade view that renders this component instead of the built-in one (custom fields, entries and components).</summary>
    public string? ViewPath { get; internal set; }
    /// <summary>Grid columns the component spans; 0 means the whole row.</summary>
    public int? ColumnSpanValue { get; internal set; }
    public int? ColumnStartValue { get; internal set; }
    /// <summary>Extra CSS classes added to the component's wrapper (CSS hooks).</summary>
    public string? ExtraClasses { get; internal set; }
    /// <summary>Extra HTML attributes added to the component's main element.</summary>
    public Dictionary<string, string> ExtraAttributeValues { get; } = new(StringComparer.Ordinal);
    /// <summary>Arbitrary view data for custom component views.</summary>
    public Dictionary<string, object?> ViewDataValues { get; } = new(StringComparer.Ordinal);
    public string? KeyValue { get; internal set; }
    /// <summary>The name the panel uses to find the component's built-in view, by default the type name without generic arity.</summary>
    public virtual string ViewName => GetType().Name.Split('`')[0];
    internal void SetVisible(Func<IReadOnlyDictionary<string, string>, bool> condition) => IsVisible = condition;
    internal void SetLabel(string label) => LabelText = label;
}

/// <summary>Fluent options shared by all components. They return the component's own type, so calls chain naturally.</summary>
public static class ComponentExtensions
{
    /// <summary>Renders the component with your own view; the view's model is the panel's ComponentView.</summary>
    public static T View<T>(this T component, string view, IReadOnlyDictionary<string, object?>? data = null) where T : Component
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(view);
        component.ViewPath = view;
        foreach (var (key, value) in data ?? new Dictionary<string, object?>()) component.ViewDataValues[key] = value;
        return component;
    }
    public static T ColumnSpan<T>(this T component, int span) where T : Component { ArgumentOutOfRangeException.ThrowIfLessThan(span, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(span, 12); component.ColumnSpanValue = span; return component; }
    public static T ColumnSpanFull<T>(this T component) where T : Component { component.ColumnSpanValue = 0; return component; }
    public static T ColumnStart<T>(this T component, int column) where T : Component { ArgumentOutOfRangeException.ThrowIfLessThan(column, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(column, 12); component.ColumnStartValue = column; return component; }
    public static T ExtraClasses<T>(this T component, string classes) where T : Component
    {
        if (classes.IndexOfAny(['"', '<', '>']) >= 0) throw new ArgumentException("Use plain class names.", nameof(classes));
        component.ExtraClasses = string.IsNullOrEmpty(component.ExtraClasses) ? classes : component.ExtraClasses + " " + classes; return component;
    }
    public static T ExtraAttributes<T>(this T component, IReadOnlyDictionary<string, string> attributes) where T : Component
    {
        foreach (var (name, value) in attributes)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_:][a-zA-Z0-9_:.-]*$") || name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Attribute '{name}' is not allowed.", nameof(attributes));
            component.ExtraAttributeValues[name] = value;
        }
        return component;
    }
    public static T Key<T>(this T component, string key) where T : Component { component.KeyValue = key; return component; }
    /// <summary>Hides the component when the condition is true for the current form state.</summary>
    public static T HiddenWhen<T>(this T component, Func<IReadOnlyDictionary<string, string>, bool> condition) where T : Component { component.SetVisible(state => !condition(state)); return component; }
    public static T VisibleWhen<T>(this T component, Func<IReadOnlyDictionary<string, string>, bool> condition) where T : Component { component.SetVisible(condition); return component; }
    public static T Hidden<T>(this T component, bool hidden = true) where T : Component { if (hidden) component.SetVisible(_ => false); return component; }
    /// <summary>Inside a <see cref="Components.Flex"/>: whether the component takes the remaining space (true, the default) or only its own width.</summary>
    public static T Grow<T>(this T component, bool grow = true) where T : Component
    {
        var classes = (component.ExtraClasses ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(c => c != "fi-sc-no-grow").ToList();
        if (!grow) classes.Add("fi-sc-no-grow");
        component.ExtraClasses = classes.Count == 0 ? null : string.Join(' ', classes);
        return component;
    }
}

/// <summary>What a component's closures see: the record (infolists, edit forms) and the current form state.</summary>
public sealed record SchemaState(object? Record, IReadOnlyDictionary<string, string> Values, string Operation = "view")
{
    public string Get(string name) => Values.GetValueOrDefault(name, "");
}

public sealed class Schema
{
    public IReadOnlyList<Component> Items { get; private set; } = [];
    public int ColumnCount { get; private set; } = 1;
    /// <summary>Whether Columns(...) was called; pages fall back to their own default (the view page uses 2) otherwise.</summary>
    public bool HasColumns { get; private set; }
    public static Schema Make() => new();
    public Schema Components(params Component[] components) { Items = components.ToArray(); return this; }
    public Schema Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, 12); ColumnCount = columns; HasColumns = true; return this; }

    public IEnumerable<Component> Flatten() => Walk(Items);
    static IEnumerable<Component> Walk(IEnumerable<Component> components)
    {
        foreach (var component in components)
        {
            yield return component;
            foreach (var child in Walk(component.Children)) yield return child;
        }
    }

    public IEnumerable<Component> Visible(IReadOnlyDictionary<string, string> state) => WalkVisible(Items, state);
    static IEnumerable<Component> WalkVisible(IEnumerable<Component> components, IReadOnlyDictionary<string, string> state)
    {
        foreach (var component in components.Where(c => c.IsVisible(state)))
        {
            yield return component;
            foreach (var child in WalkVisible(component.Children, state)) yield return child;
        }
    }
}
