using FluentValidation;

namespace SampleApp.LiveComponents;

/// <summary>A database-free form-kit demo; Save validates but does not persist anything.</summary>
public class UiForm : LiveComponent<UiForm>
{
    public string DisplayName { get; set; } = "";
    public string Bio { get; set; } = "";
    public string Visibility { get; set; } = "private";
    public bool Updates { get; set; }
    public string Status { get; set; } = "";

    public override void Rules(RuleSet<UiForm> r)
    {
        r.Field(x => x.DisplayName).NotEmpty().MaximumLength(80);
        r.Field(x => x.Bio).MaximumLength(500);
        r.Field(x => x.Visibility).Must(value => value is "private" or "public")
            .WithMessage("Choose private or public.");
    }

    public Task UpdatedDisplayName() => ValidateOnly(nameof(DisplayName));

    public async Task Save()
    {
        Status = "";
        await Validate();
        Status = "Validated. This demo does not save data.";
    }
}
