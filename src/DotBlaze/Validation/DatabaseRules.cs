using FluentValidation;

namespace DotBlaze;

/// <summary>Rules that look in the database. They run a query, so they only work with asynchronous validation (as form requests use).</summary>
public static class DatabaseRules
{
    /// <summary>
    /// No row of a model has this value yet: <c>.Unique((User u) => u.Email, ignore: user.Id)</c>. Soft-deleted rows count, because
    /// a unique index counts them too. Keep that index: two requests at the same time can both pass this rule.
    /// </summary>
    /// <param name="column">The column to look in.</param>
    /// <param name="ignore">The key of the record being updated, which may keep its value.</param>
    /// <param name="where">Look at only some rows: <c>q => q.Where(u => u.TeamId == teamId)</c>.</param>
    public static IRuleBuilderOptions<T, TValue> Unique<T, TValue, TModel>(this IRuleBuilder<T, TValue> rule, Expression<Func<TModel, TValue>> column,
        object? ignore = null, Func<Query<TModel>, Query<TModel>>? where = null) where TModel : Model<TModel>, new() =>
        rule.MustAsync(async (value, _) =>
        {
            if (value is null) return true;
            var query = Matching(Model<TModel>.WithTrashed(), column, value, where);
            if (ignore is not null)
            {
                var key = Model<TModel>.Db.Model.FindEntityType(typeof(TModel))!.FindPrimaryKey()!.Properties.Single();
                var row = Expression.Parameter(typeof(TModel));
                var id = Convert.ChangeType(ignore, Nullable.GetUnderlyingType(key.ClrType) ?? key.ClrType, System.Globalization.CultureInfo.InvariantCulture);
                query = query.Where(Expression.Lambda<Func<TModel, bool>>(
                    Expression.NotEqual(Expression.Property(row, key.PropertyInfo!), Expression.Constant(id, key.ClrType)), row));
            }
            return !await query.Exists();
        }).WithMessage("'{PropertyName}' has already been taken.");

    /// <summary>
    /// A row of a model has this value: <c>.Exists((Category c) => c.Id)</c>. Soft-deleted rows do not count.
    /// </summary>
    /// <param name="column">The column to look in.</param>
    /// <param name="where">Look at only some rows: <c>q => q.Where(c => c.IsActive)</c>.</param>
    public static IRuleBuilderOptions<T, TValue> Exists<T, TValue, TModel>(this IRuleBuilder<T, TValue> rule, Expression<Func<TModel, TValue>> column,
        Func<Query<TModel>, Query<TModel>>? where = null) where TModel : Model<TModel>, new() =>
        rule.MustAsync(async (value, _) => value is null || await Matching(Model<TModel>.Query(), column, value, where).Exists())
            .WithMessage("The selected '{PropertyName}' does not exist.");

    static Query<TModel> Matching<TModel, TValue>(Query<TModel> query, Expression<Func<TModel, TValue>> column, TValue value,
        Func<Query<TModel>, Query<TModel>>? where) where TModel : Model<TModel>, new()
    {
        // A parameter instead of a constant, so EF Core reuses the query plan.
        Expression<Func<TValue>> parameter = () => value;
        query = query.Where(Expression.Lambda<Func<TModel, bool>>(Expression.Equal(column.Body, parameter.Body), column.Parameters));
        return where is null ? query : where(query);
    }
}
