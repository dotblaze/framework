namespace SampleApp.Models;

public class MapLocation : Model<MapLocation>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Location { get; set; }
    public string? MeetingPoint { get; set; }
    public string? ServiceArea { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
