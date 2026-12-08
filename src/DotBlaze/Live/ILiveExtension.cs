using System.Text.Json;

namespace DotBlaze;

/// <summary>Opt-in package lifecycle for an ordinary Live component. Extensions are not serialized.</summary>
public interface ILiveExtensionHost
{
    IEnumerable<ILiveExtension> LiveExtensions { get; }
}

/// <summary>Package-owned lifecycle and action dispatch; normal Live security checks still run first.</summary>
public interface ILiveExtension
{
    Task Boot(LiveComponent component) => Task.CompletedTask;
    Task Updating(LiveComponent component, string property, object? value) => Task.CompletedTask;
    Task Updated(LiveComponent component, string property) => Task.CompletedTask;
    Task<bool> Call(LiveComponent component, string method, IReadOnlyList<JsonElement> arguments) => Task.FromResult(false);
}
