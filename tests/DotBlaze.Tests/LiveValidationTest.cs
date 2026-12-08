using FluentValidation;

namespace DotBlaze.Tests;

public sealed class LiveValidationProbe : LiveComponent<LiveValidationProbe>
{
    public string Title { get; set; } = "";
    public string Email { get; set; } = "";
    public bool Saved { get; set; }

    public override void Rules(RuleSet<LiveValidationProbe> r)
    {
        r.Field(x => x.Title).NotEmpty().WithMessage("Rules title").MinimumLength(10).WithMessage("Rules title");
        r.Field(x => x.Email).NotEmpty().WithMessage("Rules email");
    }

    public async Task Save()
    {
        await Validate();
        Saved = true;
    }

    public async Task SaveInline()
    {
        await Validate(r =>
        {
            r.Field(x => x.Title).NotEmpty().WithMessage("Inline title").MaximumLength(5).WithMessage("Inline too long");
            r.Field(x => x.Email).EmailAddress().WithMessage("Inline email");
        });
        Saved = true;
    }

    public Task UpdatedTitle() => ValidateOnly(nameof(Title), r =>
    {
        r.Field(x => x.Title).MaximumLength(5).WithMessage("Inline too long");
        r.Field(x => x.Email).NotEmpty().WithMessage("Never checked here");
    });

    public Task UpdatedEmail() => ValidateOnly(nameof(Email));
    public Task NullRules() => Validate(null!);
    public Task BlankProperty() => ValidateOnly(" ", _ => { });
}

public class LiveValidationTest
{
    [Fact]
    public async Task Inline_rules_replace_Rules_and_stop_the_action()
    {
        var probe = new LiveValidationProbe { Title = "Too long title", Email = "not-an-email" };
        await Assert.ThrowsAsync<LiveValidationException>(probe.SaveInline);
        Assert.False(probe.Saved);
        Assert.Equal("Inline too long", probe.Error("Title"));
        Assert.Equal("Inline email", probe.Error("Email"));

        // A passing inline set clears the previous errors, although Rules() would reject this short title.
        probe.Title = "Short"; probe.Email = "a@b.test";
        await probe.SaveInline();
        Assert.True(probe.Saved);
        Assert.False(probe.HasErrors());
    }

    [Fact]
    public async Task Rules_still_drive_the_parameterless_overloads()
    {
        var probe = new LiveValidationProbe();
        await Assert.ThrowsAsync<LiveValidationException>(probe.Save);
        Assert.Equal("Rules title", probe.Error("Title"));
        Assert.Equal("Rules email", probe.Error("Email"));

        probe.Email = "a@b.test";
        await probe.UpdatedEmail();
        Assert.False(probe.HasError("Email"));
        Assert.Equal("Rules title", probe.Error("Title"));
    }

    [Fact]
    public async Task Inline_ValidateOnly_checks_one_property_and_keeps_other_errors()
    {
        var probe = new LiveValidationProbe { Title = "Too long title" };
        probe.AddError("Email", "Earlier email error");

        await Assert.ThrowsAsync<LiveValidationException>(probe.UpdatedTitle);
        Assert.Equal("Inline too long", probe.Error("Title"));
        Assert.Equal("Earlier email error", probe.Error("Email"));
        Assert.Single(probe.Errors["Email"]);

        probe.Title = "Ok";
        await probe.UpdatedTitle();
        Assert.False(probe.HasError("Title"));
        Assert.Equal("Earlier email error", probe.Error("Email"));
    }

    [Fact]
    public async Task Inline_overloads_reject_missing_arguments()
    {
        var probe = new LiveValidationProbe();
        await Assert.ThrowsAsync<ArgumentNullException>(probe.NullRules);
        await Assert.ThrowsAsync<ArgumentException>(probe.BlankProperty);
    }
}
