using FluentValidation;
using Microsoft.AspNetCore.Mvc;

namespace SampleApp.Controllers;

/// <summary>Only in tests: a form with live validation (see tests/SampleApp.Tests/PrecognitionTest.cs).</summary>
public class PrecognitionController : BaseController
{
    public IActionResult Store(PersonRequest request) => Json(new { done = $"{request.Name} is {request.Age}" });
}

public class PersonRequest : FormRequest<PersonRequest>
{
    public record Item(string Title);

    public string Name { get; set; } = "";
    public int Age { get; set; }
    public string? Note { get; set; }
    public List<Item> Items { get; set; } = [];

    public override bool Authorize() => Name != "forbidden";

    public override void Rules(RuleSet<PersonRequest> rules)
    {
        rules.Field(x => x.Name).NotEmpty();
        rules.Field(x => x.Age).GreaterThan(17);
        rules.RuleForEach(x => x.Items).ChildRules(item => item.RuleFor(x => x.Title).NotEmpty());
    }
}
