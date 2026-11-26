using SampleApp.Models;

namespace SampleApp.Database.Seeders;

/// <summary>Run with `dotnet run -- db:seed` or `dotnet run -- migrate:fresh --seed`.</summary>
public class DatabaseSeeder : Seeder
{
    public override async Task Run()
    {
        if (!await User.Where(u => u.Email == "test@example.com").Exists())
            await User.Create(new { Name = "Test User", Email = "test@example.com", Password = "password" });

        await Call<PostSeeder>();
    }
}

public class PostSeeder : Seeder
{
    public override async Task Run()
    {
        var author = await User.Where(u => u.Email == "test@example.com").FirstOrFail();
        for (var i = 1; i <= 12; i++)
        {
            var post = new Post { UserId = author.Id };
            await post.Update(new { Title = $"Sample post {i}", Body = $"This is sample post number {i}, created by PostSeeder." });
        }
    }
}
