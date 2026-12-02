namespace DotBlaze.Schemas;

public abstract class Component
{
    public string Name { get; protected init; } = "";
    public string LabelText { get; protected set; } = "";
    public Func<IReadOnlyDictionary<string, string>, bool> IsVisible { get; protected set; } = _ => true;
    public virtual IReadOnlyList<Component> Children => [];
}

public sealed class Schema
{
    public IReadOnlyList<Component> Items { get; private set; } = [];
    public int ColumnCount { get; private set; } = 1;
    public static Schema Make() => new();
    public Schema Components(params Component[] components) { Items = components.ToArray(); return this; }
    public Schema Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ColumnCount = columns; return this; }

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
