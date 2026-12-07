namespace DotBlaze.Widgets;

/// <summary>
/// The base of dashboard and page widgets. Built-in widgets have panel views; a custom widget sets <see cref="View"/>
/// to its own Razor/Blade view, whose model is the widget instance (call GetViewData() for extra data).
/// </summary>
public abstract class Widget
{
    /// <summary>Order on the dashboard (lower first).</summary>
    public virtual int Sort => 0;
    /// <summary>Grid columns the widget spans (out of the dashboard's columns), or "full".</summary>
    public virtual string ColumnSpan => "1";
    public virtual string? Heading => null;
    public virtual string? Description => null;
    /// <summary>A custom view for this widget; null uses the built-in view for its type.</summary>
    public virtual string? View => null;
    /// <summary>Reloads the widget every interval (for example "10s"), or never when null.</summary>
    public virtual string? PollingInterval => null;
    public virtual Task<bool> CanView() => Task.FromResult(true);
    /// <summary>Loads the widget's data before rendering.</summary>
    public virtual Task Load() => Task.CompletedTask;
    public virtual string ViewName => GetType().BaseType is { IsAbstract: true } parent && parent != typeof(Widget) ? parent.Name.Split('`')[0] : GetType().Name.Split('`')[0];
}
