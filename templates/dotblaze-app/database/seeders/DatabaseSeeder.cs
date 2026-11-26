using DotBlazeApp.Models;

namespace DotBlazeApp.Database.Seeders;

/// <summary>Run with `dotnet run -- db:seed` or `dotnet run -- migrate:fresh --seed`.</summary>
public class DatabaseSeeder : Seeder
{
    public override async Task Run()
    {
        if (!await User.Where(u => u.Email == "test@example.com").Exists())
            await User.Factory().Create(new { Name = "Test User", Email = "test@example.com" });

        // More fake users: await User.Factory().CreateMany(10);

        // Call other seeders here: await Call<PostSeeder>();
    }
}
