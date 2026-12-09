using System.Text.Json;

namespace DotBlaze.Support.Maps;

/// <summary>Bounded, lossless JSON state shared by editable maps and map displays.</summary>
public static class MapState
{
    public const int MaximumJsonLength = 1_000_000;
    public const int MaximumFeatures = 1000;
    public const int MaximumCoordinates = 10_000;
    public const string EmptyFeatureCollection = "{\"type\":\"FeatureCollection\",\"features\":[]}";
    public static IReadOnlyList<string> AllShapes { get; } = Array.AsReadOnly(new[] { "polygon", "rectangle", "polyline", "marker" });

    public static string FromValue(object? value) => value switch
    {
        null => "null",
        string text => string.IsNullOrWhiteSpace(text) ? "null" : text,
        JsonElement element => element.GetRawText(),
        _ => JsonSerializer.Serialize(value)
    };

    public static object? Convert(JsonElement value, Type type)
    {
        if (type == typeof(string)) return value.GetRawText();
        if (type == typeof(JsonElement)) return value.Clone();
        if (type == typeof(JsonElement?)) return value.ValueKind == JsonValueKind.Null ? null : value.Clone();
        throw new InvalidCastException("Map fields need a JSON string or JsonElement property.");
    }

    public static JsonElement Point(string? value)
    {
        var root = Parse(value);
        if (root.ValueKind == JsonValueKind.Null) return root;
        Require(root.ValueKind == JsonValueKind.Object, "Expected a point object or null.");
        Require(root.EnumerateObject().Count() == 2 && root.TryGetProperty("lat", out _) && root.TryGetProperty("lng", out _), "A point must contain only lat and lng.");
        Coordinate(root.GetProperty("lat"), 90);
        Coordinate(root.GetProperty("lng"), 180);
        return root;
    }

    public static MapPoint? ReadPoint(string? value)
    {
        var root = Point(value);
        return root.ValueKind == JsonValueKind.Null ? null : new(root.GetProperty("lat").GetDouble(), root.GetProperty("lng").GetDouble());
    }

    public static JsonElement GeoJson(string? value, IReadOnlyList<string>? allowedShapes = null, int maxShapes = MaximumFeatures)
    {
        var root = Parse(value);
        if (root.ValueKind == JsonValueKind.Null) return root;
        Require(root.ValueKind == JsonValueKind.Object && HasType(root, "FeatureCollection") && root.TryGetProperty("features", out _), "Expected a GeoJSON FeatureCollection.");
        var features = root.GetProperty("features");
        Require(features.ValueKind == JsonValueKind.Array && features.GetArrayLength() <= Math.Min(maxShapes, MaximumFeatures), "Too many shapes or invalid features.");
        allowedShapes ??= AllShapes;
        var positions = 0;
        foreach (var feature in features.EnumerateArray())
        {
            Require(feature.ValueKind == JsonValueKind.Object && HasType(feature, "Feature")
                && feature.TryGetProperty("geometry", out _) && feature.TryGetProperty("properties", out _), "Expected a GeoJSON Feature with geometry and properties.");
            Require(feature.GetProperty("properties").ValueKind is JsonValueKind.Object or JsonValueKind.Null, "Feature properties must be an object or null.");
            if (feature.TryGetProperty("id", out var id)) Require(id.ValueKind is JsonValueKind.String or JsonValueKind.Number, "Invalid feature id.");
            var geometry = feature.GetProperty("geometry");
            Require(geometry.ValueKind == JsonValueKind.Object && geometry.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String
                && geometry.TryGetProperty("coordinates", out _), "Invalid geometry.");
            var coordinates = geometry.GetProperty("coordinates");
            switch (geometry.GetProperty("type").GetString())
            {
                case "Point":
                    Require(allowedShapes.Contains("marker"), "Markers are not allowed.");
                    Position(coordinates, ref positions);
                    break;
                case "LineString":
                    Require(allowedShapes.Contains("polyline"), "Polylines are not allowed.");
                    Line(coordinates, 2, ref positions);
                    break;
                case "Polygon":
                    Require(allowedShapes.Contains("polygon") || allowedShapes.Contains("rectangle"), "Polygons are not allowed.");
                    Require(coordinates.ValueKind == JsonValueKind.Array && coordinates.GetArrayLength() > 0, "A polygon needs a ring.");
                    foreach (var ring in coordinates.EnumerateArray())
                    {
                        Line(ring, 4, ref positions);
                        Require(SamePosition(ring[0], ring[ring.GetArrayLength() - 1]), "Polygon rings must be closed.");
                    }
                    if (!allowedShapes.Contains("polygon")) Require(IsRectangle(coordinates), "Only rectangles are allowed.");
                    break;
                default: throw new FormatException("Only Point, LineString and Polygon geometries are supported.");
            }
        }
        return root;
    }

    public static bool IsEmptyPoint(string value)
    {
        try { return Point(value).ValueKind == JsonValueKind.Null; }
        catch (FormatException) { return false; }
    }
    public static bool IsEmptyGeoJson(string value)
    {
        try
        {
            var root = GeoJson(value);
            return root.ValueKind == JsonValueKind.Null || root.GetProperty("features").GetArrayLength() == 0;
        }
        catch (FormatException) { return false; }
    }

    static JsonElement Parse(string? value)
    {
        if (value?.Length > MaximumJsonLength) throw new FormatException("Map state is too large.");
        try
        {
            using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(value) ? "null" : value, new JsonDocumentOptions { MaxDepth = 24 });
            CheckMembers(document.RootElement);
            return document.RootElement.Clone();
        }
        catch (JsonException error) { throw new FormatException("Invalid map JSON.", error); }
    }
    static void CheckMembers(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                Require(names.Add(property.Name), "Duplicate JSON members are not allowed.");
                CheckMembers(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) CheckMembers(item);
    }
    static bool HasType(JsonElement element, string type) => element.TryGetProperty("type", out var kind) && kind.ValueKind == JsonValueKind.String && kind.GetString() == type;
    static void Coordinate(JsonElement value, int bound) => Require(value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
        && double.IsFinite(number) && number >= -bound && number <= bound, "Coordinates must be finite numbers within geographic bounds.");
    static void Position(JsonElement value, ref int count)
    {
        Require(++count <= MaximumCoordinates, "Too many coordinates.");
        Require(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 2, "Coordinates must be [longitude, latitude].");
        Coordinate(value[0], 180); Coordinate(value[1], 90);
    }
    static void Line(JsonElement value, int minimum, ref int count)
    {
        Require(value.ValueKind == JsonValueKind.Array && value.GetArrayLength() >= minimum, "Not enough coordinates.");
        foreach (var point in value.EnumerateArray()) Position(point, ref count);
    }
    static bool SamePosition(JsonElement a, JsonElement b) => a[0].GetDouble() == b[0].GetDouble() && a[1].GetDouble() == b[1].GetDouble();
    static bool IsRectangle(JsonElement coordinates)
    {
        if (coordinates.GetArrayLength() != 1 || coordinates[0].GetArrayLength() != 5) return false;
        var ring = coordinates[0];
        var points = ring.EnumerateArray().Take(4).Select(p => (X: p[0].GetDouble(), Y: p[1].GetDouble())).ToArray();
        return points.Distinct().Count() == 4 && points.Select(p => p.X).Distinct().Count() == 2 && points.Select(p => p.Y).Distinct().Count() == 2
            && Enumerable.Range(0, 4).All(i => points[i].X == points[(i + 1) % 4].X || points[i].Y == points[(i + 1) % 4].Y);
    }
    static void Require(bool valid, string message) { if (!valid) throw new FormatException(message); }
}
