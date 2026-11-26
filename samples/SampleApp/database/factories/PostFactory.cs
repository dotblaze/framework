using SampleApp.Models;

namespace SampleApp.Database.Factories;

/// <summary>Fake posts: <c>await Post.Factory().For(user).CreateMany(3)</c>.</summary>
public class PostFactory : Factory<Post>
{
    public override Post Definition() => new()
    {
        Title = Faker.Lorem.Sentence(4).TrimEnd('.'),
        Body = Faker.Lorem.Paragraphs(2),
    };
}
