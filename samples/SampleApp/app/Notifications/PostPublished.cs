using SampleApp.Models;

namespace SampleApp.Notifications;

/// <summary>Tells the author their post is live: by email, in the notifications page, and live in the browser.</summary>
public class PostPublished : Notification, IShouldQueue
{
    public required Post Post { get; init; }

    public override string[] Via(object notifiable) => ["mail", "database", "broadcast"];

    public override MailMessage ToMail(object notifiable) => new MailMessage()
        .Subject($"Your post \"{Post.Title}\" is live")
        .View("mail/post-published", Post);

    public override object ToArray(object notifiable) => new
    {
        postId = Post.Id,
        title = Post.Title,
        url = URL.Route("posts.show", new { post = Post.Id }),
    };
}
