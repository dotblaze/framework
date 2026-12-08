using DotBlaze.Schemas;
using DotBlaze.Forms.Components;

namespace SampleApp.Panel.Resources.Showcase.Forms;

/// <summary>
/// A custom field: subclass Field&lt;T&gt;, add its options and validation, and give it a view. Without .View(...) the panel
/// would look for /Views/Panel/Components/StarRating.blade.html.
/// </summary>
public sealed class StarRating : Field<StarRating>
{
    StarRating(string name) : base(name) { InputType = "star-rating"; DefaultValue = "0"; }
    public static StarRating Make(string name) => new StarRating(name).View("/app/Panel/Resources/Showcase/Forms/StarRating.blade.html");
    public int StarCount { get; private set; } = 5;
    public StarRating Stars(int count) { ArgumentOutOfRangeException.ThrowIfLessThan(count, 1); StarCount = count; return this; }
    public override Type ItemValueType => typeof(int);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state) =>
        int.TryParse(value, out var stars) && stars >= 0 && stars <= StarCount ? null : Message("stars", $"Choose between 0 and {StarCount} stars.");
}
