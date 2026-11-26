using FluentValidation;

namespace SampleApp.Requests;

public class ForgotPasswordRequest : FormRequest<ForgotPasswordRequest>
{
    public string Email { get; set; } = "";

    public override void Rules(RuleSet<ForgotPasswordRequest> r) => r.Field(x => x.Email).NotEmpty().EmailAddress();
}
