using FluentValidation;
using SampleApp.Models;

namespace SampleApp.Requests;

public class RegisterRequest : FormRequest<RegisterRequest>
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string PasswordConfirmation { get; set; } = "";

    public override void Rules(RuleSet<RegisterRequest> r)
    {
        r.Field(x => x.Name).NotEmpty().MaximumLength(255);
        r.Field(x => x.Email).NotEmpty().EmailAddress().MaximumLength(255)
            .MustAsync(async (email, _) => !await User.Where(u => u.Email == email).Exists())
            .WithMessage("This email is already registered.");
        r.Field(x => x.Password).NotEmpty().MinimumLength(8);
        r.Field(x => x.PasswordConfirmation).Equal(x => x.Password).WithMessage("The passwords do not match.");
    }
}
