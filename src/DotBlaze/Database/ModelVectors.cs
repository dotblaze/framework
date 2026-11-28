namespace DotBlaze;

/// <summary>Vector functions for LINQ model queries, translated to pgvector SQL by the PostgreSQL driver.</summary>
public static class VectorSql
{
    /// <summary>Cosine distance (pgvector <c>column &lt;=&gt; vector</c>): 0 = same direction, 2 = opposite.</summary>
    public static double CosineDistance(float[]? column, float[] vector) =>
        column is null ? double.NaN : VectorMath.CosineDistance(column, vector);
}

public sealed partial class Query<T>
{
    /// <summary>
    /// Models whose <paramref name="column"/> (a <c>float[]</c> property on a <c>vector</c> column) has a cosine similarity of at
    /// least <paramref name="minSimilarity"/> to <paramref name="vector"/>, most similar first unless <paramref name="order"/> is false.
    /// PostgreSQL with pgvector only.
    /// </summary>
    public Query<T> WhereVectorSimilarTo(Expression<Func<T, float[]?>> column, float[] vector, double minSimilarity = 0.6, bool order = true)
    {
        var query = Where(Lambda<bool>(column, distance => Expression.GreaterThanOrEqual(
            Expression.Subtract(Expression.Constant(1d), distance), Boxed(minSimilarity)), vector));
        return order ? query.OrderByVectorDistance(column, vector) : query;
    }

    /// <summary>Models whose cosine distance to <paramref name="vector"/> is at most <paramref name="maxDistance"/>.</summary>
    public Query<T> WhereVectorDistanceLessThan(Expression<Func<T, float[]?>> column, float[] vector, double maxDistance) =>
        Where(Lambda<bool>(column, distance => Expression.LessThanOrEqual(distance, Boxed(maxDistance)), vector));

    /// <summary>Order by cosine distance to <paramref name="vector"/>, nearest first.</summary>
    public Query<T> OrderByVectorDistance(Expression<Func<T, float[]?>> column, float[] vector) =>
        OrderBy(Lambda<double>(column, distance => distance, vector));

    Expression<Func<T, TResult>> Lambda<TResult>(Expression<Func<T, float[]?>> column, Func<System.Linq.Expressions.Expression, System.Linq.Expressions.Expression> body, float[] vector)
    {
        if (!db.Driver.SupportsVectors)
            throw new NotSupportedException($"Vector similarity queries need PostgreSQL with the pgvector extension; the '{db.ConnectionName}' connection does not support them. " +
                                            "Load the models and rank them in memory with VectorMath.RankBySimilarity instead.");
        VectorMath.ToLiteral(vector);   // validates: non-empty, finite
        var distance = Expression.Call(typeof(VectorSql).GetMethod(nameof(VectorSql.CosineDistance))!, column.Body, Boxed(vector));
        return Expression.Lambda<Func<T, TResult>>(body(distance), column.Parameters);
    }

    // A parameter (not a constant) so EF sends a query parameter.
    static System.Linq.Expressions.Expression Boxed<TValue>(TValue value) =>
        Expression.Convert(Expression.Property(Expression.Constant(new Box(value)), nameof(Box.Value)), typeof(TValue));
}
