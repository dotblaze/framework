using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace DotBlaze.Tables.Columns.Summarizers;

/// <summary>
/// A summary under a column: Sum, Average, Count or Range. Tables show one row for the current page and one for all
/// (filtered) records; grouped tables also summarize each group. Database tables compute the all-records summary in SQL.
/// </summary>
public abstract class Summarizer
{
    public string? LabelText { get; private set; }
    public Func<object?, string>? Formatter { get; private set; }
    public string? MoneyCurrency { get; private set; }
    public int MoneyDivideBy { get; private set; }
    public int? NumericDecimals { get; private set; }
    public string? PrefixText { get; private set; }
    public string? SuffixText { get; private set; }
    public abstract string DefaultLabel { get; }
    public string DisplayLabel => LabelText ?? DefaultLabel;

    public Summarizer Label(string label) { LabelText = label; return this; }
    public Summarizer Money(string currency = "USD", int divideBy = 0) { MoneyCurrency = currency; MoneyDivideBy = divideBy; return this; }
    public Summarizer Numeric(int decimalPlaces = 2) { NumericDecimals = decimalPlaces; return this; }
    public Summarizer FormatStateUsing(Func<object?, string> format) { Formatter = format; return this; }
    public Summarizer Prefix(string prefix) { PrefixText = prefix; return this; }
    public Summarizer Suffix(string suffix) { SuffixText = suffix; return this; }


    /// <summary>Summarizes the column states of in-memory records.</summary>
    public abstract object? Summarize(IReadOnlyList<object?> states);
    /// <summary>Summarizes a model property over a query in the database.</summary>
    public abstract Task<object?> Summarize<T>(IQueryable<T> query, string path) where T : class;

    /// <summary>The summary as text, formatted by the summarizer, else like the column's values.</summary>
    public virtual string Format(object? value, Column column)
    {
        if (value is null) return "–";
        string text;
        if (Formatter is not null) text = Formatter(value);
        else if (MoneyCurrency is not null) text = Formatting.Money(value, MoneyCurrency, MoneyDivideBy);
        else if (NumericDecimals is int places) text = Formatting.Numeric(value, places);
        else text = FormatDefault(value, column);
        return PrefixText + text + SuffixText;
    }
    protected virtual string FormatDefault(object? value, Column column) => column switch
    {
        TextColumn { MoneyCurrency: not null } or TextColumn { IsNumeric: true } or TextColumn { DateFormat: not null } => column.Format(value),
        _ when Formatting.TryNumber(value, out var number) => Formatting.Numeric(value, number == decimal.Truncate(number) ? 0 : 2),
        _ => Support.PropertyPath.Format(value)
    };

    protected static IEnumerable<decimal> Numbers(IEnumerable<object?> states) =>
        states.Select(s => Formatting.TryNumber(s, out var n) ? (decimal?)n : null).OfType<decimal>();

    /// <summary>query.Select(record =&gt; (double?)record.Path).</summary>
    protected static IQueryable<double?> Doubles<T>(IQueryable<T> query, string path)
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = Support.PropertyPath.Access(parameter, path);
        return query.Select(Expression.Lambda<Func<T, double?>>(Expression.Convert(member, typeof(double?)), parameter));
    }
}

public sealed class Sum : Summarizer
{
    public static Sum Make() => new();
    public override string DefaultLabel => "Sum";
    public override object? Summarize(IReadOnlyList<object?> states) => Numbers(states).Sum();
    public override async Task<object?> Summarize<T>(IQueryable<T> query, string path) where T : class => await Doubles(query, path).SumAsync() ?? 0;
}

public sealed class Average : Summarizer
{
    public static Average Make() => new();
    public override string DefaultLabel => "Average";
    public override object? Summarize(IReadOnlyList<object?> states) => Numbers(states).ToArray() is { Length: > 0 } numbers ? numbers.Average() : null;
    public override async Task<object?> Summarize<T>(IQueryable<T> query, string path) where T : class => await Doubles(query, path).AverageAsync();
}

/// <summary>Counts the records (or, with Filled(), the records with a value).</summary>
public sealed class Count : Summarizer
{
    public static Count Make() => new();
    public bool CountsFilledOnly { get; private set; }
    public Count Filled(bool enabled = true) { CountsFilledOnly = enabled; return this; }
    public override string DefaultLabel => "Count";
    public override object? Summarize(IReadOnlyList<object?> states) =>
        CountsFilledOnly ? states.Count(s => s is not null && (s is not string text || text.Length > 0) && s is not false) : states.Count;
    public override async Task<object?> Summarize<T>(IQueryable<T> query, string path) where T : class
    {
        if (!CountsFilledOnly) return await query.CountAsync();
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = Support.PropertyPath.Access(parameter, path);
        Expression filled = member.Type.IsValueType && Nullable.GetUnderlyingType(member.Type) is null
            ? member.Type == typeof(bool) ? member : Expression.Constant(true)
            : Expression.NotEqual(member, Expression.Constant(null, member.Type));
        return await query.Where(Expression.Lambda<Func<T, bool>>(filled, parameter)).CountAsync();
    }
    protected override string FormatDefault(object? value, Column column) => Formatting.Numeric(value, 0);
}

/// <summary>The smallest and largest value: "10 - 250".</summary>
public sealed class Range : Summarizer
{
    public static Range Make() => new();
    public override string DefaultLabel => "Range";
    public override object? Summarize(IReadOnlyList<object?> states)
    {
        var values = states.Where(s => s is IComparable).Cast<IComparable>().ToList();
        if (values.Count == 0) return null;
        values.Sort((a, b) => a.CompareTo(b));
        return (values[0], values[^1]);
    }
    public override async Task<object?> Summarize<T>(IQueryable<T> query, string path) where T : class
    {
        var parameter = Expression.Parameter(typeof(T), "record");
        var member = Support.PropertyPath.Access(parameter, path);
        var type = member.Type.IsValueType && Nullable.GetUnderlyingType(member.Type) is null ? typeof(Nullable<>).MakeGenericType(member.Type) : member.Type;
        var selector = Expression.Lambda(typeof(Func<,>).MakeGenericType(typeof(T), type), Expression.Convert(member, type), parameter);
        var select = typeof(Queryable).GetMethods().First(m => m.Name == nameof(Queryable.Select) && m.GetParameters()[1].ParameterType.GetGenericArguments()[0].GetGenericArguments().Length == 2)
            .MakeGenericMethod(typeof(T), type);
        var values = select.Invoke(null, [query, selector])!;
        async Task<object?> Aggregate(string name)
        {
            var method = typeof(EntityFrameworkQueryableExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .First(m => m.Name == name && m.IsGenericMethodDefinition && m.GetParameters().Length == 2).MakeGenericMethod(type);
            var task = (Task)method.Invoke(null, [values, CancellationToken.None])!;
            await task;
            return task.GetType().GetProperty("Result")!.GetValue(task);
        }
        var min = await Aggregate("MinAsync");
        var max = await Aggregate("MaxAsync");
        return min is null && max is null ? null : (min, max);
    }
    public override string Format(object? value, Column column)
    {
        if (value is ValueTuple<IComparable, IComparable> pair) return base.Format(pair.Item1, column) + " - " + base.Format(pair.Item2, column);
        if (value is ValueTuple<object?, object?> any) return base.Format(any.Item1, column) + " - " + base.Format(any.Item2, column);
        return base.Format(value, column);
    }
}
