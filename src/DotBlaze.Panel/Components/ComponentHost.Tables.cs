using DotBlaze.Tables;
using DotBlaze.Support;
using DotBlaze.Tables.Columns;

namespace DotBlaze.Components;

public sealed partial class ComponentHost
{
    public void Table<T>(string name, Table<T> table, Func<Query<T>> query, Func<T, string> key, Func<T, Task<bool>> authorize, Func<T, Task<bool>>? authorizeUpdate = null) where T : Model<T>, new()
    {
        Name(name);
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
    internal sealed record TableResult(IReadOnlyList<object> Records, int Total, int Page, int LastPage, Panel.TableDetails Details);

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
            var keyName = Facade.Resolve<DatabaseManager>().Context(typeof(T).GetCustomAttributes(typeof(ConnectionAttribute), true).OfType<ConnectionAttribute>().FirstOrDefault()?.Name)
                .Model.FindEntityType(typeof(T))?.FindPrimaryKey()?.Properties.Single().Name
                ?? throw new InvalidOperationException("A table requires a single model key.");
            var page = await Panel.TableQuery<T>.Read(table, state.QueryState(table.AreFiltersDeferred), query, [keyName], key, async record =>
            {
                if (!await authorize(record)) throw new AuthorizationException();
                return Array.Empty<DotBlaze.Actions.Action>();
            });
            return new(page.Rows.Select(r => r.Record!).ToArray(), page.Total, page.Page, page.LastPage, Panel.TableDetails.For(page)!);
        }
    }
}
