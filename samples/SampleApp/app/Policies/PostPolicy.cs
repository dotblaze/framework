using SampleApp.Models;

namespace SampleApp.Policies;

/// <summary>Found automatically for Post. Used by Authorize("update", post) in PostController and Can(...) in views.</summary>
public class PostPolicy : Policy<Post>
{
    public bool Update(User user, Post post) => post.UserId == user.Id;

    public bool Delete(User user, Post post) => post.UserId == user.Id;
}
