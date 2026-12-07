namespace DotBlaze.Infolists.Components;

public sealed class TextEntry : Entry<TextEntry>
{
    TextEntry(string name) : base(name) { }
    public bool IsBadge { get; private set; }
    public static TextEntry Make(string name) => new(name);
    public TextEntry Badge(bool badge = true) { IsBadge = badge; return this; }
}
