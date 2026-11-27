using FluentValidation;
using FluentValidation.Results;

namespace DotBlaze;

/// <summary>Standalone validation with the same rules as form requests.</summary>
public static class Validator
{
    public static RuleSet<T> Make<T>(Action<RuleSet<T>> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var rules = new RuleSet<T>();
        configure(rules);
        return rules;
    }

    public static Task<ValidationResult> Validate<T>(T value, Action<RuleSet<T>> configure, CancellationToken cancellation = default) =>
        Make(configure).ValidateAsync(value, cancellation);

    public static Task ValidateOrThrow<T>(T value, Action<RuleSet<T>> configure, CancellationToken cancellation = default) =>
        Make(configure).ValidateAndThrowAsync(value, cancellation);
}
