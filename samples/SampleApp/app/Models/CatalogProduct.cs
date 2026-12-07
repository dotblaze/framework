namespace SampleApp.Models;

/// <summary>A product of the table showcase (Panel → Showcase → Products). Each user has their own demo catalog.</summary>
public class CatalogProduct : Model<CatalogProduct>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    [Fillable] public string Name { get; set; } = "";
    [Fillable] public string Sku { get; set; } = "";
    [Fillable] public string Category { get; set; } = "";
    [Fillable] public string Status { get; set; } = "draft";
    [Fillable] public double Price { get; set; }
    [Fillable] public int Stock { get; set; }
    [Fillable] public double? Rating { get; set; }
    [Fillable] public bool IsFeatured { get; set; }
    [Fillable] public bool IsVisible { get; set; } = true;
    [Fillable] public string? Color { get; set; }
    /// <summary>Comma-separated tags.</summary>
    [Fillable] public string Tags { get; set; } = "";
    [Fillable] public string Description { get; set; } = "";
    public DateTime? PublishedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public User? User { get; set; }

    public static readonly Dictionary<string, string> Categories = new()
    {
        ["audio"] = "Audio", ["computers"] = "Computers", ["home"] = "Home", ["outdoor"] = "Outdoor", ["wearables"] = "Wearables"
    };
    public static readonly Dictionary<string, string> Statuses = new() { ["draft"] = "Draft", ["published"] = "Published", ["archived"] = "Archived" };

    /// <summary>A small SVG avatar (initials on a color) as a data URL, so the demo needs no image files.</summary>
    public static string Avatar(string text, string color)
    {
        var initials = string.Concat(text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpperInvariant(w[0])));
        var svg = $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 40 40'><rect width='40' height='40' fill='{color}'/><text x='20' y='25' font-family='Arial' font-size='15' font-weight='600' fill='white' text-anchor='middle'>{initials}</text></svg>";
        return "data:image/svg+xml;charset=utf-8," + Uri.EscapeDataString(svg);
    }
    /// <summary>The product's "image": an avatar in its color.</summary>
    public string Image => Avatar(Name, Color ?? "#71717a");
    /// <summary>Avatars of the tags, for the stacked image column.</summary>
    public IReadOnlyList<string> TagImages => Tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select((tag, i) => Avatar(tag, new[] { "#6366f1", "#0ea5e9", "#10b981", "#f59e0b", "#ef4444" }[i % 5])).ToArray();
}
