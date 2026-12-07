namespace SampleApp.Models;

/// <summary>A record with one column per form field kind, edited by the "Form showcase" panel resource.</summary>
public class FormShowcase : Model<FormShowcase>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    // Text inputs
    public string Name { get; set; } = "";
    public string? Email { get; set; }
    public string? Website { get; set; }
    public string? Phone { get; set; }
    public string? Sku { get; set; }
    public decimal? Price { get; set; }
    public int? Quantity { get; set; }
    public string? Description { get; set; }
    public string? Reference { get; set; }
    // Choices
    public string? Category { get; set; }
    public string Technologies { get; set; } = "[]";
    public string? Country { get; set; }
    public bool IsFeatured { get; set; }
    public bool IsActive { get; set; }
    public string Features { get; set; } = "[]";
    public string? Plan { get; set; }
    public string? Status { get; set; }
    public string Channels { get; set; } = "[]";
    // Dates
    public DateOnly? ReleaseDate { get; set; }
    public DateTime? PublishAt { get; set; }
    public string? OpensAt { get; set; }
    // Rich content
    public string? Content { get; set; }
    public string? Notes { get; set; }
    public string? Snippet { get; set; }
    // Collections
    public string Tags { get; set; } = "[]";
    public string? Keywords { get; set; }
    public string Meta { get; set; } = "{}";
    public string Links { get; set; } = "[]";
    public string Blocks { get; set; } = "[]";
    // Uploads
    public string? Cover { get; set; }
    public string Attachments { get; set; } = "[]";
    // Misc
    public string? Color { get; set; }
    public string? Accent { get; set; }
    public int Rating { get; set; }
    public string PriceRange { get; set; } = "[]";
    public int Stars { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
