using FluentValidation;

namespace SampleApp.Requests;

public class ResetPasswordRequest : FormRequest<ResetPasswordRequest>
{
    public string Token { get; set; } = "";
    public string Email { get; set; } = "";
    public string Password { get; set; } = "";
    public string PasswordConfirmation { get; set; } = "";

    public override void Rules(RuleSet<ResetPasswordRequest> r)
    {
        r.Field(x => x.Token).NotEmpty();
        r.Field(x => x.Email).NotEmpty().EmailAddress();
        r.Field(x => x.Password).NotEmpty().MinimumLength(8);
        r.Field(x => x.PasswordConfirmation).Equal(x => x.Password).WithMessage("The passwords do not match.");
    }
}
