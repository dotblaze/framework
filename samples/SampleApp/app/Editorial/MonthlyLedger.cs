using DotBlaze.ActivityLog;
using DotBlaze.Invoice;
using DotBlaze.Recurring;
using DotBlaze.Settings;

namespace SampleApp.Editorial;

public sealed record LedgerEntry(long Number, DateOnly Due, decimal Amount, string Currency);

/// <summary>One host-configured monthly series per team. The original anchor and price stay fixed.</summary>
public sealed class MonthlyLedger(long teamId, DateOnly anchor, long price)
{
    string Scope => EditorialTeam.Scope(teamId);
    public Task PostThrough(DateOnly today) => DB.Transaction(async () =>
    {
        if (price <= 0 || await EditorialTeam.Query().Find(teamId) == null) throw new ArgumentException("Invalid plan.");
        var schedule = new Recurrence(anchor, Period.Month);
        var cursor = new Setting<int>("monthly.posted", 0, scope: Scope);
        var state = await cursor.Read();
        var index = state.Value;
        var series = new NumberSeries(Scope, "monthly");
        while (index - state.Value < 12 && schedule.Occurrence(index) <= today)
        {
            var due = schedule.Occurrence(index);
            await series.Issue([new Line("Monthly service", new(price, "IDR", 0), 1, 0)], async (number, total) =>
            {
                var key = $"monthly.{due:yyyyMMdd}";
                await new Setting<LedgerEntry?>(key, null, scope: Scope)
                    .Set(new(number, due, total.Gross.Value, total.Gross.Currency), 0);
                await new Activity(Scope, "scheduler").Record("ledger", key, "invoice.posted", new Dictionary<string, Change>());
            });
            index++;
        }
        if (index != state.Value) await cursor.Set(index, state.Revision);
    });
}
