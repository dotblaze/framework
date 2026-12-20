namespace DotBlaze.Invoice;

using DotBlaze.Money;

public sealed record Line(string Label, Amount Price, decimal Quantity, decimal TaxRate);
public sealed record Totals(Amount Net, Amount Tax, Amount Gross);
/// <summary>Allocate and persist in one transaction. Retry the whole operation on StaleSettingException.</summary>
public sealed class NumberSeries(string scope, string series)
{
    public Task Issue(IEnumerable<Line> lines, Func<long, Totals, Task> persist) => DB.Transaction(async () =>
    {
        var totals = Calculator.Calculate(lines);
        var counter = new Settings.Setting<long>("invoice." + series, 0, scope: scope);
        var current = await counter.Read();
        var next = checked(current.Value + 1);
        await counter.Set(next, current.Revision);
        await persist(next, totals);
    });
}

public static class Calculator
{
    public static Totals Calculate(IEnumerable<Line> lines)
    {
        Amount? net = null, tax = null;
        foreach (var line in lines)
        {
            if (line.Quantity <= 0 || line.Price.Value < 0 || line.TaxRate is < 0 or > 1 || string.IsNullOrWhiteSpace(line.Label))
                throw new ArgumentException("Invalid invoice line.");
            var subtotal = line.Price.Scale(line.Quantity);
            var charge = subtotal.Scale(line.TaxRate);
            net = net == null ? subtotal : net + subtotal;
            tax = tax == null ? charge : tax + charge;
        }
        return net == null ? throw new ArgumentException("Empty invoice.") : new(net, tax!, net + tax!);
    }
}
