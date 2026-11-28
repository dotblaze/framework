using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DotBlaze.Support;

/// <summary>
/// In-memory vector helpers: rank rows on databases without pgvector (SQLite stores vectors as JSON text),
/// or compare embeddings in tests.
/// </summary>
public static class VectorMath
{
    /// <summary>Cosine similarity: 1 = same direction, 0 = unrelated, -1 = opposite. A zero vector has similarity 0.</summary>
    public static double CosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException($"Vectors have different dimensions ({a.Length} and {b.Length}).");
        double dot = 0, left = 0, right = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            left += (double)a[i] * a[i];
            right += (double)b[i] * b[i];
        }
        return left == 0 || right == 0 ? 0 : dot / (Math.Sqrt(left) * Math.Sqrt(right));
    }

    /// <summary>Cosine distance, as pgvector's <c>&lt;=&gt;</c> operator: <c>1 - CosineSimilarity</c> (0 to 2).</summary>
    public static double CosineDistance(ReadOnlySpan<float> a, ReadOnlySpan<float> b) => 1 - CosineSimilarity(a, b);

    /// <summary>The text form <c>[0.1,0.2]</c>: pgvector's input format and a JSON array.</summary>
    public static string ToLiteral(ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty) throw new ArgumentException("A vector needs at least one dimension.", nameof(vector));
        var sb = new StringBuilder("[");
        for (var i = 0; i < vector.Length; i++)
        {
            if (!float.IsFinite(vector[i])) throw new ArgumentException("Vector values must be finite numbers.", nameof(vector));
            if (i > 0) sb.Append(',');
            sb.Append(vector[i].ToString(CultureInfo.InvariantCulture));
        }
        return sb.Append(']').ToString();
    }

    /// <summary>Read a vector stored as text (<c>[0.1,0.2]</c>, e.g. a JSON column on SQLite).</summary>
    public static float[] Parse(string value) =>
        JsonSerializer.Deserialize<float[]>(value) ?? throw new FormatException("The value is not a vector.");

    /// <summary>
    /// Items ordered by cosine similarity to <paramref name="query"/>, most similar first. Items without a vector, or below
    /// <paramref name="minSimilarity"/>, are left out.
    /// </summary>
    public static List<VectorMatch<T>> RankBySimilarity<T>(this IEnumerable<T> items, Func<T, float[]?> vector, float[] query,
        double? minSimilarity = null, int? limit = null)
    {
        var ranked = items
            .Select(item => (Item: item, Vector: vector(item)))
            .Where(x => x.Vector is not null)
            .Select(x => new VectorMatch<T>(x.Item, CosineSimilarity(x.Vector, query)))
            .Where(m => minSimilarity is null || m.Similarity >= minSimilarity)
            .OrderByDescending(m => m.Similarity);
        return [.. limit is { } n ? ranked.Take(n) : ranked];
    }
}

/// <summary>An item with its cosine similarity to the query vector.</summary>
public sealed record VectorMatch<T>(T Item, double Similarity);
