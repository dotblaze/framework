namespace DotBlaze.Schemas.Components;

public class Section : Component
{
    IReadOnlyList<Component> children = [];
    public override IReadOnlyList<Component> Children => children;
    public int ColumnCount { get; private set; } = 1;
    public string? DescriptionText { get; private set; }
    public Section() { ColumnSpanValue = 0; }
    public static Section Make(string heading) => new() { LabelText = heading };
    public Section Schema(params Component[] components) { children = components.ToArray(); return this; }
    public Section Columns(int columns) { ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1); ColumnCount = columns; return this; }
    public Section Description(string text) { DescriptionText = text; return this; }
    public Section Visible(Func<IReadOnlyDictionary<string, string>, bool> condition) { IsVisible = condition; return this; }
}
