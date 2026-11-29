using FluentValidation;

namespace SampleApp.LiveComponents;

/// <summary>A database-free form-kit demo; Save validates but does not persist anything.</summary>
public class UiForm : LiveComponent<UiForm>
{
    public string DisplayName { get; set; } = "";
    public string Bio { get; set; } = "";
    public string Visibility { get; set; } = "private";
    public List<string> Languages { get; set; } = ["en"];
    public bool Updates { get; set; }
    public string Status { get; set; } = "";

    public static readonly IReadOnlyDictionary<string, string> LanguageNames = new Dictionary<string, string>
    {
        ["en"] = "English", ["id"] = "Indonesian", ["jv"] = "Javanese", ["su"] = "Sundanese", ["ms"] = "Malay",
        ["ja"] = "Japanese", ["ko"] = "Korean", ["zh"] = "Mandarin", ["ar"] = "Arabic", ["nl"] = "Dutch",
        ["fr"] = "French", ["de"] = "German", ["es"] = "Spanish", ["pt"] = "Portuguese", ["vi"] = "Vietnamese",
    };

    public override void Rules(RuleSet<UiForm> r)
    {
        r.Field(x => x.DisplayName).NotEmpty().MaximumLength(80);
        r.Field(x => x.Bio).MaximumLength(500);
        r.Field(x => x.Visibility).Must(value => value is "private" or "public")
            .WithMessage("Choose private or public.");
        r.Field(x => x.Languages).NotEmpty().WithMessage("Choose at least one language.")
            .Must(values => values.All(LanguageNames.ContainsKey)).WithMessage("Choose languages from the list.");
    }

    public Task UpdatedDisplayName() => ValidateOnly(nameof(DisplayName));

    public async Task Save()
    {
        Status = "";
        await Validate();
        Status = "Validated. This demo does not save data.";
    }
}
