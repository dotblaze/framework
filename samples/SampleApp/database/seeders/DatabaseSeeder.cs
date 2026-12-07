using SampleApp.Database.Factories;
using SampleApp.Models;

namespace SampleApp.Database.Seeders;

/// <summary>Run with `dotnet run -- db:seed` or `dotnet run -- migrate:fresh --seed`.</summary>
public class DatabaseSeeder : Seeder
{
    public override async Task Run()
    {
        if (!await User.Where(u => u.Email == "test@example.com").Exists())
            await User.Factory().Create(new { Name = "Test User", Email = "test@example.com" });

        await Call<PostSeeder>();
        await Call<CatalogProductSeeder>();
    }
}

public class PostSeeder : Seeder
{
    public override async Task Run()
    {
        var author = await User.Where(u => u.Email == "test@example.com").FirstOrFail();
        await Post.Factory().For(author).CreateMany(12);

        // A few other authors with posts of their own.
        await User.Factory().Has(Post.Factory().Count(2)).CreateMany(3);
    }
}
