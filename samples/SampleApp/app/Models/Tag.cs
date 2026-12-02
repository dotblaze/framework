namespace SampleApp.Models;

public class Tag : Model<Tag>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public User? User { get; set; }
    public List<Post> Posts { get; set; } = [];
}
