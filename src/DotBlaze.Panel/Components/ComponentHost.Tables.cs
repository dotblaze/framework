using DotBlaze.Tables;
using DotBlaze.Support;
using DotBlaze.Tables.Columns;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    public void Table<T>(string name, Table<T> table, Func<Query<T>> query, Func<T, string> key, Func<T, Task<bool>> authorize, Func<T, Task<bool>>? authorizeUpdate = null) where T : Model<T>, new()
    {
        Name(name);
        if (table.HasContentLayout || table.GroupDefinitions.Count > 0 || table.ColumnDefinitions.Any(c => c.Summarizers.Count > 0)
            || table.AreFiltersDeferred || table.FilterDefinitions.Any(f => f is DotBlaze.Tables.Filters.QueryBuilder || f is DotBlaze.Tables.Filters.SelectFilter { IsMultiple: true } || f.StateKeys.Count != 1))
            throw new NotSupportedException("Standalone tables do not support grouped/content layouts, summaries, deferred or multi-value filters yet.");
        Tables.Add(name, new TableDefinition<T>(table, query, key, authorize, authorizeUpdate));
    }

    internal abstract class TableDefinition
    {
        public abstract ITable Settings { get; }
        public abstract Task<TableResult> Read(ComponentTableState state);
        public abstract Task<object> Find(string id);
        public abstract string Key(object record);
        public abstract Task<string?> Update(string id, string column, string value);
    }
    internal sealed record TableResult(IReadOnlyList<object> Records, int Total, int Page, int LastPage);

    sealed class TableDefinition<T>(Table<T> table, Func<Query<T>> query, Func<T, string> key, Func<T, Task<bool>> authorize, Func<T, Task<bool>>? authorizeUpdate) : TableDefinition where T : Model<T>, new()
    {
        public override ITable Settings => table;
        public override string Key(object record) => key((T)record);
        public override async Task<object> Find(string id)
        {
            // Resolve inside the declared scope, never with an unscoped Model.Find().
            var record = table.HasCustomRecords
                ? table.ApplyToRecords(new()).SingleOrDefault(r => key(r) == id)
                : await (table.QueryModifier is { } modify ? modify(query()) : query()).Find(id);
            if (record is null) throw new AuthorizationException();
            if (!await authorize(record)) throw new AuthorizationException();
            return record;
        }
        public override async Task<string?> Update(string id, string name, string value)
        {
            var record = (T)await Find(id);
            var column = table.ColumnDefinitions.OfType<EditableColumn>().SingleOrDefault(c => c.Name == name && !c.IsHidden) ?? throw new AuthorizationException();
            if (authorizeUpdate is null || !await authorizeUpdate(record) || column.IsDisabledFor(record)) throw new AuthorizationException();
            value = column.Normalize(value);
            if (column.Validate(value) is { } error) return error;
            if (column.UpdateStateCallback is not null)
            {
                if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, value);
                await column.UpdateStateCallback(record, value);
                if (column.AfterStateUpdatedCallback is not null) await column.AfterStateUpdatedCallback(record, value);
            }
            else
            {
                var properties = PropertyPath.Resolve(typeof(T), name);
                if (properties.Length != 1 || properties[0].SetMethod?.IsPublic != true) throw new InvalidOperationException("Editable columns require a direct writable property or UpdateStateUsing().");
                object? converted;
                try { converted = PropertyPath.Convert(value, properties[0].PropertyType); }
                catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException or ArgumentException) { return "The value is invalid."; }
                if (column.BeforeStateUpdatedCallback is not null) await column.BeforeStateUpdatedCallback(record, converted);
                properties[0].SetValue(record, converted); await record.Save();
                if (column.AfterStateUpdatedCallback is not null) await column.AfterStateUpdatedCallback(record, converted);
            }
            return null;
        }
        public override async Task<TableResult> Read(ComponentTableState state)
        {
            var input = state.QueryState();
            var perPage = table.PerPage(input);
            IReadOnlyList<T> records;
            int total;
            if (table.HasCustomRecords)
            {
                var all = table.ApplyToRecords(input);
                total = all.Count;
                records = perPage == 0 ? all : all.Skip((input.Page - 1) * perPage).Take(perPage).ToArray();
            }
            else
            {
                var source = table.Apply(query(), input);
                if (perPage == 0) { records = (await source.Take(10000).Get()).ToList(); total = records.Count; }
                else { var page = await source.Paginate(perPage, input.Page); records = page.Items.ToList(); total = page.Total; }
            }
            foreach (var record in records) if (!await authorize(record)) throw new AuthorizationException();
            return new(records.Cast<object>().ToArray(), total, input.Page, perPage == 0 ? 1 : Math.Max(1, (int)Math.Ceiling((double)total / perPage)));
        }
    }
}
