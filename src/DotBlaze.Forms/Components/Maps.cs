using System.Globalization;
using System.Text.Json;
using DotBlaze.Support.Maps;

namespace DotBlaze.Forms.Components;

public interface IPointMapField : IMapComponent
{
    bool IsDraggable { get; }
    bool CanClickToPlace { get; }
    bool ShowsCoordinateInputs { get; }
    string? LatitudeFieldName { get; }
    string? LongitudeFieldName { get; }
    string ReadSplitState(IReadOnlyDictionary<string, string> state);
    void WriteSplitState(IDictionary<string, string> state, string value);
}

/// <summary>Map field options and JSON conversion shared by point and geometry pickers.</summary>
public abstract class MapField<TSelf> : Field<TSelf>, IMapComponent where TSelf : MapField<TSelf>
{
    protected MapField(string name) : base(name) { DefaultValue = "null"; }
    public MapOptions MapOptions { get; } = new();
    public TSelf DefaultCenter(double latitude, double longitude) { MapOptions.SetCenter(latitude, longitude); return Self; }
    public TSelf DefaultZoom(int zoom) { MapOptions.SetZoom(zoom); return Self; }
    public TSelf MapHeight(string height) { MapOptions.SetHeight(height); return Self; }
    public TSelf MapHeight(int pixels) => MapHeight(pixels.ToString(CultureInfo.InvariantCulture));
    public TSelf Tiles(string url, string attribution, int maxZoom = 19) { MapOptions.SetTiles(url, attribution, maxZoom); return Self; }
    public TSelf PhotonUrl(string url) { MapOptions.SetPhotonUrl(url); return Self; }
    public override Type ItemValueType => typeof(JsonElement);
    protected abstract JsonElement ParseState(string value);
    public override string ReadValue(object? value) => ParseState(MapState.FromValue(value)).GetRawText();
    public override object? ConvertValue(string value, Type type) => MapState.Convert(ParseState(value), type);
    protected override string? ValidateValue(string value, IReadOnlyDictionary<string, string> state)
    {
        try { ParseState(value); }
        catch (FormatException error) { return Message("map", $"{ValidationName}: {error.Message}"); }
        return base.ValidateValue(value, state);
    }
}

/// <summary>Shared point picker base; fluent methods retain the concrete MapPicker or LocationPicker type.</summary>
public abstract class PointMapField<TSelf> : MapField<TSelf>, IPointMapField where TSelf : PointMapField<TSelf>
{
    protected PointMapField(string name) : base(name) { InputType = "map-picker"; }
    public bool IsDraggable { get; private set; } = true;
    public bool CanClickToPlace { get; private set; } = true;
    public bool ShowsCoordinateInputs { get; private set; }
    public string? LatitudeFieldName { get; private set; }
    public string? LongitudeFieldName { get; private set; }
    public TSelf Draggable(bool enabled = true) { IsDraggable = enabled; return Self; }
    public TSelf ClickToPlace(bool enabled = true) { CanClickToPlace = enabled; return Self; }
    public TSelf CoordinateInputs(bool enabled = true) { ShowsCoordinateInputs = enabled; return Self; }
    public TSelf LatitudeField(string name) { LatitudeFieldName = CoordinateField(name, LongitudeFieldName); return Self; }
    public TSelf LongitudeField(string name) { LongitudeFieldName = CoordinateField(name, LatitudeFieldName); return Self; }
    string CoordinateField(string name, string? other)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name == Name || name == other) throw new ArgumentException("Coordinate fields must have distinct names.", nameof(name));
        return name;
    }
    protected override JsonElement ParseState(string value) => MapState.Point(value);
    public override bool IsEmpty(string value) => MapState.IsEmptyPoint(value);

    /// <summary>Hydrates a virtual map from its configured latitude/longitude fields. Both targets must be configured.</summary>
    public string ReadSplitState(IReadOnlyDictionary<string, string> state)
    {
        if (LatitudeFieldName is null || LongitudeFieldName is null) throw new InvalidOperationException("Configure both LatitudeField and LongitudeField.");
        var latitude = state.GetValueOrDefault(LatitudeFieldName, "");
        var longitude = state.GetValueOrDefault(LongitudeFieldName, "");
        if (string.IsNullOrWhiteSpace(latitude) && string.IsNullOrWhiteSpace(longitude)) return "null";
        if (!double.TryParse(latitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(longitude, NumberStyles.Float, CultureInfo.InvariantCulture, out var lng)) throw new FormatException("Invalid split map coordinates.");
        if (!double.IsFinite(lat) || lat is < -90 or > 90 || !double.IsFinite(lng) || lng is < -180 or > 180) throw new FormatException("Invalid split map coordinates.");
        return JsonSerializer.Serialize(new MapPoint(lat, lng));
    }

    /// <summary>Call after map validation and before validating/saving target fields. Never trusts posted split coordinate values.</summary>
    public void WriteSplitState(IDictionary<string, string> state, string value)
    {
        var point = MapState.ReadPoint(value);
        if (LatitudeFieldName is not null) state[LatitudeFieldName] = point?.Latitude.ToString("R", CultureInfo.InvariantCulture) ?? "";
        if (LongitudeFieldName is not null) state[LongitudeFieldName] = point?.Longitude.ToString("R", CultureInfo.InvariantCulture) ?? "";
    }
}

public sealed class MapPicker : PointMapField<MapPicker>
{
    MapPicker(string name) : base(name) { }
    public static MapPicker Make(string name) => new(name);
}

public sealed class LocationPicker : PointMapField<LocationPicker>
{
    LocationPicker(string name) : base(name) { InputType = "location-picker"; }
    public static LocationPicker Make(string name) => new(name);
    public bool IsSearchable { get; private set; } = true;
    public bool CanLocateUser { get; private set; } = true;
    public string? AddressFieldName { get; private set; }
    public LocationPicker Searchable(bool enabled = true) { IsSearchable = enabled; return this; }
    public LocationPicker LocateUser(bool enabled = true) { CanLocateUser = enabled; return this; }
    public LocationPicker AddressField(string name) { ArgumentException.ThrowIfNullOrWhiteSpace(name); AddressFieldName = name; return this; }
}

public sealed class GeoJsonPicker : MapField<GeoJsonPicker>
{
    GeoJsonPicker(string name) : base(name) { InputType = "geojson-picker"; DefaultValue = MapState.EmptyFeatureCollection; }
    public static GeoJsonPicker Make(string name) => new(name);
    public IReadOnlyList<string> AllowedShapes { get; private set; } = MapState.AllShapes;
    public int MaximumShapes { get; private set; } = MapState.MaximumFeatures;
    public bool IsSearchable { get; private set; }
    public GeoJsonPicker Shapes(params string[] shapes)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        if (shapes.Length == 0 || shapes.Any(s => !MapState.AllShapes.Contains(s))) throw new ArgumentException("Use polygon, rectangle, polyline or marker.", nameof(shapes));
        AllowedShapes = Array.AsReadOnly(shapes.Distinct().ToArray()); return this;
    }
    public GeoJsonPicker MaxShapes(int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MapState.MaximumFeatures);
        MaximumShapes = count; return this;
    }
    public GeoJsonPicker Searchable(bool enabled = true) { IsSearchable = enabled; return this; }
    protected override JsonElement ParseState(string value) => MapState.GeoJson(value, AllowedShapes, MaximumShapes);
    public override bool IsEmpty(string value) => MapState.IsEmptyGeoJson(value);
}
