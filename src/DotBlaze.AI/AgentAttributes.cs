namespace DotBlaze.ArtificialIntelligence;

/// <summary>The provider (and, in order, its failover providers) an agent uses when a call does not name one.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class ProviderAttribute : Attribute
{
    public ProviderAttribute(params string[] providers)
    {
        if (providers.Length == 0 || providers.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Name at least one provider.", nameof(providers));
        Providers = providers;
    }
    public IReadOnlyList<string> Providers { get; }
}

/// <summary>The text model an agent uses when a call does not name one.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class ModelAttribute(string model) : Attribute
{
    public string Model { get; } = model;
}

[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class TemperatureAttribute(double temperature) : Attribute
{
    public float Temperature { get; } = (float)temperature;
}

[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class MaxTokensAttribute(int tokens) : Attribute
{
    public int Tokens { get; } = tokens;
}

/// <summary>The maximum number of model/tool round trips in one prompt.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class MaxStepsAttribute(int steps) : Attribute
{
    public int Steps { get; } = steps;
}

/// <summary>A deadline, in seconds, covering a complete prompt including its tool loop.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class TimeoutAttribute(int seconds) : Attribute
{
    public int Seconds { get; } = seconds;
}

/// <summary>Use the provider's configured (or built-in) cheapest text model, <c>models:cheapest</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class UseCheapestModelAttribute : Attribute;

/// <summary>Use the provider's configured (or built-in) most capable text model, <c>models:smartest</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class UseSmartestModelAttribute : Attribute;

/// <summary>Ask providers that support it (Anthropic) to cache the stable request prefix.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class CachePromptAttribute : Attribute;

/// <summary>Which configured model tier to use when no model is named.</summary>
public enum AiModelTier
{
    Default,
    Cheapest,
    Smartest,
}
