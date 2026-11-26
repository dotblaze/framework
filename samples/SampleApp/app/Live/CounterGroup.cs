namespace SampleApp.LiveComponents;

/// <summary>A parent with child components: children keep their own state when the parent re-renders.</summary>
public class CounterGroup : LiveComponent
{
    public int Counters { get; set; } = 1;
    public string Title { get; set; } = "Counters";

    public void Add() => Counters = Math.Min(Counters + 1, 5);
}
