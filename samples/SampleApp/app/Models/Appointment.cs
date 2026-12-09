namespace SampleApp.Models;

public class Appointment : Model<Appointment>
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string Title { get; set; } = "";
    [Cast(typeof(AppointmentWallClockCast))]
    public DateTime StartsAt { get; set; }
    [Cast(typeof(AppointmentWallClockCast))]
    public DateTime EndsAt { get; set; }
    public bool AllDay { get; set; }
    public string Room { get; set; } = "room-a";
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}
