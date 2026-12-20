namespace DotBlaze.Geography;

public interface IGeocoder
{
    Task<Point?> Locate(string address, CancellationToken cancellationToken = default);
}
public readonly record struct Point
{
    public double Latitude { get; }
    public double Longitude { get; }
    public Point(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) throw new ArgumentOutOfRangeException();
        Latitude = latitude;
        Longitude = longitude;
    }

    public double KilometersTo(Point other)
    {
        const double rad = Math.PI / 180;
        var a = Math.Pow(Math.Sin((Latitude - other.Latitude) * rad / 2), 2)
            + Math.Cos(Latitude * rad) * Math.Cos(other.Latitude * rad)
            * Math.Pow(Math.Sin((Longitude - other.Longitude) * rad / 2), 2);
        return 12742.0176 * Math.Asin(Math.Sqrt(Math.Clamp(a, 0, 1)));
    }
}
