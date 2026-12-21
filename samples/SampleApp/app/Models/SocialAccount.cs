namespace SampleApp.Models;

/// <summary>A GitHub/Google/Microsoft account linked to a user: the provider's own id identifies it, never its email.</summary>
public class SocialAccount : Model<SocialAccount>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Provider { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
