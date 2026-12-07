namespace DotBlaze.Panel.Live;

/// <summary>Table features of relation managers: editable columns (select, toggle, checkbox, text input).</summary>
public sealed partial class RelationManagerComponent
{
    /// <summary>
    /// Saves the value of an editable column for a related record. The column must be a visible editable column of the
    /// manager's table and the record must belong to the relationship (the manager's query is scoped to the owner) and be editable.
    /// </summary>
    public async Task UpdateColumnState(string record, string column, string value)
    {
        if (record is null || column is null || value is null || record.Length > 100 || column.Length > 200 || value.Length > 10000)
            throw new LiveException("Invalid column state.");
        Manager = await Resolve(true);
        ResetErrors("tableColumns");
        var error = await Manager.UpdateColumnState(record, column, value);
        if (error is not null)
        {
            AddError("tableColumns", error);
            Notifications.Notification.Make().Title(error).Danger().Send();
            return;
        }
        Notifications.Notification.Make().Title("Saved").Success().Send();
    }
}
