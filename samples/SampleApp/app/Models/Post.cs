namespace SampleApp.Models;

public class Post : Model<Post>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    [Fillable] public string Title { get; set; } = "";
    [Fillable] public string Body { get; set; } = "";
    public string? CoverPath { get; set; }
    public string Links { get; set; } = "[]";
    public List<Tag> Tags { get; set; } = [];
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    public User? User { get; set; }

    [Appends] public string Excerpt => Str.Limit(Body, 120);

    public static Query<Post> Latest(Query<Post> q) => q.OrderByDesc(p => p.Id);
}
