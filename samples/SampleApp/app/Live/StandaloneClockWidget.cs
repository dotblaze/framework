using DotBlaze.Widgets;

namespace SampleApp.LiveComponents;

/// <summary>A custom standalone widget showing lazy loading and polling without panel context.</summary>
public sealed class StandaloneClockWidget : Widget
{
    public override string? View => "components.clock";
    public override string? Heading => "Server clock";
    public override bool IsLazy => true;
    public override string? PollingInterval => "10s";
    public string Time { get; private set; } = "";
    public override Task<bool> CanView() => Task.FromResult(Auth.Check());
    public override Task Load() { Time = DateTime.UtcNow.ToString("HH:mm:ss 'UTC'"); return Task.CompletedTask; }
}
