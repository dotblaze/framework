namespace SampleApp.LiveComponents;

/// <summary>The classic live component: state in public properties, actions as public methods.</summary>
public class Counter : LiveComponent
{
    public int Count { get; set; }

    /// <summary>Set by the parent; [Locked] so the browser cannot change it.</summary>
    [Locked] public int Step { get; set; } = 1;

    public void Increment() => Count += Step;

    public void Decrement() => Count -= Step;
}
