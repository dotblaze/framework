namespace DotBlaze.Tables.Filters;

public sealed class SelectFilter
{
    public string Name { get; }
    public string LabelText { get; private set; }
    public IReadOnlyDictionary<string, string> Choices { get; private set; } = new Dictionary<string, string>();
    SelectFilter(string name) { Name = name; LabelText = name; }
    public static SelectFilter Make(string name) => new(name);
    public SelectFilter Label(string label) { LabelText = label; return this; }
    public SelectFilter Options(IReadOnlyDictionary<string, string> choices) { Choices = new Dictionary<string, string>(choices); return this; }
}
