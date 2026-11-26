using FluentValidation;
using SampleApp.Models;

namespace SampleApp.Requests;

public class LoginRequest : FormRequest<LoginRequest>
{
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public bool Remember { get; set; }

    public override void Rules(RuleSet<LoginRequest> r)
    {
        r.Field(x => x.Email).NotEmpty().EmailAddress();
        r.Field(x => x.Password).NotEmpty();
    }
}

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

public class PostRequest : FormRequest<PostRequest>
{
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";

    public override void Rules(RuleSet<PostRequest> r)
    {
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);
        r.Field(x => x.Body).NotEmpty();
    }
}
