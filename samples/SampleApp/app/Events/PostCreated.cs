using SampleApp.Models;

namespace SampleApp.Events;

/// <summary>
/// Broadcast right away (not through the queue) on the public "posts" channel: open post lists refresh themselves
/// (see the layout and PostSearch).
/// </summary>
public sealed record PostCreated(Post Post) : IShouldBroadcastNow
{
    public IEnumerable<Channel> BroadcastOn() => [new Channel("posts")];

    public object BroadcastWith() => new { id = Post.Id, title = Post.Title, author = Post.User?.Name };
}
