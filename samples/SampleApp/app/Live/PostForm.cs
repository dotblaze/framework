using FluentValidation;
using SampleApp.Models;
using SampleApp.Notifications;

namespace SampleApp.LiveComponents;

/// <summary>
/// The "new post" form: validated as you leave each field, with an optional cover image uploaded in the background.
/// The view is also a plain HTML form posting to PostController.Store, so it works without JavaScript.
/// </summary>
public class PostForm : LiveComponent<PostForm>
{
    const long MaxCoverBytes = 2 * 1024 * 1024;

    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public LiveFile? Cover { get; set; }

    public override void Rules(RuleSet<PostForm> r)
    {
        r.Field(x => x.Title).NotEmpty().MaximumLength(255);
        r.Field(x => x.Body).NotEmpty();
        r.Field(x => x.Cover)
            .Must(f => f is null || f.IsImage).WithMessage("The cover must be an image.")
            .Must(f => f is null || f.Size <= MaxCoverBytes).WithMessage("The cover may not be larger than 2 MB.");
    }

    // Real-time validation, one field at a time.
    public Task UpdatedTitle() => ValidateOnly(nameof(Title));
    public Task UpdatedBody() => ValidateOnly(nameof(Body));
    public Task UpdatedCover() => ValidateOnly(nameof(Cover));

    public void RemoveCover() => Cover = null;

    public async Task Save()
    {
        await Validate();

        var user = Auth.User<User>()!;
        var post = new Post { UserId = user.Id, Title = Title, Body = Body };
        if (Cover is not null) post.CoverPath = await Cover.Store("covers", "public");
        await post.Save();
        await user.Notify(new PostPublished { Post = post });
        await Event.Dispatch(new Events.PostCreated(post));

        Flash("status", "Post created.");
        RedirectRoute("posts.show", new { post = post.Id });
    }
}
