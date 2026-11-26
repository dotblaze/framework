using FluentValidation;

namespace SampleApp.Requests;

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
