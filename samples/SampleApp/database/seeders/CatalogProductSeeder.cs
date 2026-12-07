using SampleApp.Models;

namespace SampleApp.Database.Seeders;

/// <summary>Demo products for the table showcase: <c>dotnet run -- db:seed --class=CatalogProductSeeder</c>, or the "Seed demo products" button.</summary>
public class CatalogProductSeeder : Seeder
{
    public override async Task Run()
    {
        foreach (var user in await User.All()) await Seed(user.Id);
    }

    static readonly (string Name, string Category, double Price, string Color, string Tags)[] Products =
    [
        ("Aurora Headphones", "audio", 199, "#6366f1", "wireless,noise cancelling"), ("Pulse Earbuds", "audio", 89.5, "#0ea5e9", "wireless,sport"),
        ("Studio Monitor", "audio", 349, "#18181b", "studio"), ("Vinyl Turntable", "audio", 279, "#b45309", "retro,analog"),
        ("Nimbus Laptop 14", "computers", 1299, "#71717a", "laptop,ultrabook"), ("Nimbus Laptop 16", "computers", 1899, "#3f3f46", "laptop,pro"),
        ("Mechanical Keyboard", "computers", 149, "#ef4444", "keyboard,rgb"), ("Ergo Mouse", "computers", 59, "#10b981", "mouse"),
        ("4K Monitor", "computers", 499, "#2563eb", "display,4k"), ("Smart Lamp", "home", 39.99, "#f59e0b", "smart home,lighting"),
        ("Air Purifier", "home", 229, "#14b8a6", "air,smart home"), ("Espresso Machine", "home", 649, "#7c2d12", "coffee"),
        ("Robot Vacuum", "home", 399, "#52525b", "cleaning,smart home"), ("Trail Backpack", "outdoor", 119, "#15803d", "hiking"),
        ("Camping Tent", "outdoor", 289, "#65a30d", "camping"), ("Solar Charger", "outdoor", 79, "#eab308", "solar,charging"),
        ("Insulated Bottle", "outdoor", 29.5, "#06b6d4", "hydration"), ("Fitness Watch", "wearables", 249, "#db2777", "fitness,gps"),
        ("Smart Ring", "wearables", 299, "#a855f7", "sleep,health"), ("VR Headset", "wearables", 499, "#4f46e5", "vr,gaming"),
        ("Kids Tracker", "wearables", 69, "#f97316", "gps,kids"), ("Desk Speaker", "audio", 129, "#0f766e", "bluetooth"),
        ("USB-C Dock", "computers", 189, "#334155", "dock,usb-c"), ("Garden Sensor", "outdoor", 49, "#16a34a", "garden,smart home")
    ];

    /// <summary>Creates the demo products for a user (when they have none yet).</summary>
    public static async Task Seed(long userId)
    {
        if (await CatalogProduct.Where(p => p.UserId == userId).Exists()) return;
        var statuses = new[] { "published", "published", "draft", "archived", "published" };
        var now = DateTime.UtcNow;
        for (var i = 0; i < Products.Length; i++)
        {
            var (name, category, price, color, tags) = Products[i];
            var status = statuses[i % statuses.Length];
            await new CatalogProduct
            {
                UserId = userId, Name = name, Sku = $"SKU-{1000 + i * 7}", Category = category, Status = status, Price = price,
                Stock = (i * 37) % 120, Rating = i % 6 == 5 ? null : Math.Round(3 + (i * 13 % 20) / 10.0, 1),
                IsFeatured = i % 4 == 0, IsVisible = i % 7 != 3, Color = color, Tags = tags,
                Description = $"**{name}** — a demo product in *{CatalogProduct.Categories[category]}*.",
                PublishedAt = status == "published" ? now.AddDays(-(i * 3) - 1) : null
            }.Save();
        }
    }
}
