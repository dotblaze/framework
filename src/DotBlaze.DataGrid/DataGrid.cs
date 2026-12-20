namespace DotBlaze.DataGrid;

public sealed record Edit(long Id, long Revision, Dictionary<string, string> Values);
public sealed class RowConflictException(long rowId) : InvalidOperationException($"Conflict on row {rowId}.")
{
    public long RowId { get; } = rowId;
}

public sealed class Grid<T>(Func<int, int, Task<IReadOnlyList<T>>> authorizedPage,
    IReadOnlyDictionary<string, Func<string, bool>> editable, Func<Edit, Task<bool>> authorizedCompareAndSwap)
{
    public Task<IReadOnlyList<T>> Window(int start, int size) => start >= 0 && size is > 0 and <= 200
        ? authorizedPage(start, size) : throw new ArgumentOutOfRangeException(nameof(size));

    public Task Paste(Edit[] rows)
    {
        if (rows.Length is 0 or > 200 || rows.Select(r => r?.Id).Distinct().Count() != rows.Length ||
            rows.Any(r => r == null || r.Values is not { Count: > 0 } ||
                r.Values.Any(c => c.Value == null || !editable.TryGetValue(c.Key, out var valid) || !valid(c.Value))))
            throw new ArgumentException("Invalid batch or locked column.");
        return DB.Transaction(async () =>
        {
            foreach (var row in rows)
                if (!await authorizedCompareAndSwap(row)) throw new RowConflictException(row.Id);
        });
    }

    public static decimal Sum(string name, IReadOnlyDictionary<string, decimal> values, IReadOnlyDictionary<string, string[]> formulas)
    {
        HashSet<string> stack = [];
        Dictionary<string, decimal> cache = new();
        decimal Evaluate(string column)
        {
            if (values.TryGetValue(column, out var number) || cache.TryGetValue(column, out number)) return number;
            if (!stack.Add(column) || stack.Count > 64) throw new InvalidOperationException("Circular or deep formula.");
            var result = formulas[column].Sum(Evaluate);
            stack.Remove(column);
            return cache[column] = result;
        }
        return Evaluate(name);
    }
}
