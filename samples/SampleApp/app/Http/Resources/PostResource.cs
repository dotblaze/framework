using SampleApp.Models;

namespace SampleApp.Resources;

/// <summary>A post for JSON:API clients: GET /api/json/posts?include=author&amp;fields[posts]=title.</summary>
public class PostResource : JsonApiResource<Post>
{
    protected override object Attributes(Post post) => new
    {
        post.Title,
        post.Body,
        WordCount = Lazy(() => post.Body.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length),
        post.CreatedAt,
    };

    protected override void Relationships(JsonApiRelationships<Post> relationships) => relationships
        .One(p => p.User, new AuthorResource(), name: "author")
        .Many(p => p.Tags, new TagResource());

    protected override object Links(Post post) => new { self = URL.Route("api.json.posts.show", new { post = post.Id }) };
}

public class AuthorResource : JsonApiResource<User>
{
    // No email address: anyone can call the API.
    protected override object Attributes(User user) => new { user.Name };
    protected override void Relationships(JsonApiRelationships<User> relationships) => relationships.Many(u => u.Posts, new PostResource());
}

public class TagResource : JsonApiResource<Tag>
{
    protected override object Attributes(Tag tag) => new { tag.Name };
}
