using FluentValidation;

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
