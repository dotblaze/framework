namespace DotBlaze.Tables.Columns.Layout;

/// <summary>
/// A layout of columns. Passing a layout to Table.Columns() turns the table's rows into stacked records
/// (or cards with Table.ContentGrid()), like Filament's Split, Stack and Panel.
/// </summary>
public abstract class LayoutComponent : Column
{
    protected LayoutComponent(IEnumerable<Column> children) : base("layout") { Children = children.ToArray(); }
    public IReadOnlyList<Column> Children { get; }
    public override object? State(object record) => null;
    /// <summary>Breakpoint from which the layout is horizontal (sm, md, lg, xl); below it the children stack.</summary>
    public string? FromBreakpoint { get; protected set; }
    /// <summary>The leaf columns inside this layout (and nested layouts).</summary>
    public IEnumerable<Column> Leaves() => Children.SelectMany(c => c is LayoutComponent layout ? layout.Leaves() : [c]);
}

/// <summary>Columns side by side; below the breakpoint set by From() they stack.</summary>
public sealed class Split : LayoutComponent
{
    Split(IEnumerable<Column> children) : base(children) { }
    public static Split Make(params Column[] children) => new(children);
    public Split From(string breakpoint)
    {
        if (breakpoint is not ("sm" or "md" or "lg" or "xl" or "2xl")) throw new ArgumentException("Use sm, md, lg, xl or 2xl.", nameof(breakpoint));
        FromBreakpoint = breakpoint; return this;
    }
}

/// <summary>Columns on top of each other.</summary>
public sealed class Stack : LayoutComponent
{
    Stack(IEnumerable<Column> children) : base(children) { }
    public static Stack Make(params Column[] children) => new(children);
    /// <summary>Space between the stacked columns: 1, 2 or 3.</summary>
    public int SpaceValue { get; private set; }
    public Stack Space(int space) { SpaceValue = Math.Clamp(space, 0, 3); return this; }
}

/// <summary>A gray panel under the row's main content, optionally collapsible.</summary>
public sealed class Panel : LayoutComponent
{
    Panel(IEnumerable<Column> children) : base(children) { }
    public static Panel Make(params Column[] children) => new(children);
    public bool IsCollapsible { get; private set; }
    public bool IsCollapsedByDefault { get; private set; } = true;
    public Panel Collapsible(bool collapsible = true, bool collapsed = true) { IsCollapsible = collapsible; IsCollapsedByDefault = collapsed; return this; }
    public Panel Collapsed(bool collapsed = true) { IsCollapsible = true; IsCollapsedByDefault = collapsed; return this; }
}
