using DotBlazeApp.Models;

namespace DotBlazeApp.Database.Seeders;

/// <summary>Run with `dotnet run -- db:seed` or `dotnet run -- migrate:fresh --seed`.</summary>
public class DatabaseSeeder : Seeder
{
    public override async Task Run()
    {
        if (!await User.Where(u => u.Email == "test@example.com").Exists())
            await User.Create(new { Name = "Test User", Email = "test@example.com", Password = "password" });

        // Call other seeders here: await Call<PostSeeder>();
    }
}
