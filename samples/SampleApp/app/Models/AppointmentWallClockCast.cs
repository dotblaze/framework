using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace SampleApp.Models;

// The sample stores wall-clock values, not instants. UTC is only the database encoding
// required by PostgreSQL's default timestamp mapping; never shift the clock via ToUniversalTime.
public sealed class AppointmentWallClockCast() : ValueConverter<DateTime, DateTime>(
    value => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    value => DateTime.SpecifyKind(value, DateTimeKind.Unspecified));
