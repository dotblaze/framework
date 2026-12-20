namespace DotBlaze.Recurring;

public enum Period { Day, Week, Month, Year }
public sealed record Recurrence(DateOnly Start, Period Period, int Interval = 1)
{
    public DateOnly Occurrence(int index)
    {
        if (index < 0 || Interval < 1) throw new ArgumentOutOfRangeException();
        int n = checked(index * Interval);
        return Period switch
        {
            Period.Day => Start.AddDays(n),
            Period.Week => Start.AddDays(checked(7 * n)),
            Period.Month => Start.AddMonths(n),
            Period.Year => Start.AddYears(n),
            _ => throw new ArgumentException("Unknown period.")
        };
    }
}
