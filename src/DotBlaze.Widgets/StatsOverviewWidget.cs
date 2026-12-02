namespace DotBlaze.Widgets;

public abstract class StatsOverviewWidget
{
    public virtual Task<bool> CanView() => Task.FromResult(true);
    public abstract Task<IReadOnlyList<Stat>> GetStats();
}

public sealed class Stat
{
    public required string Label { get; init; }
    public required string Value { get; init; }
    public string? DescriptionText { get; private set; }
    public static Stat Make(string label, object value) => new() { Label = label, Value = Support.PropertyPath.Format(value) };
    public Stat Description(string description) { DescriptionText = description; return this; }
}
