namespace DotBlaze;

/// <summary>
/// A five-field cron expression (minute hour day-of-month month day-of-week) with <c>*</c>, lists (<c>1,15</c>),
/// ranges (<c>1-5</c>), steps (<c>*/10</c>, <c>0-30/5</c>), and <c>L</c> (last day of the month) in the day-of-month field.
/// Day-of-week is 0-6 from Sunday (7 is Sunday too). Like cron, when both day fields are restricted a day matches either.
/// </summary>
public sealed class CronExpression
{
    readonly bool[] minutes = new bool[60], hours = new bool[24], days = new bool[32], months = new bool[13], weekdays = new bool[7];
    readonly bool lastDay, anyDay, anyWeekday;

    CronExpression(string[] f)
    {
        Fill(f[0], 0, 59, minutes);
        Fill(f[1], 0, 23, hours);
        lastDay = f[2] == "L";
        if (!lastDay) Fill(f[2], 1, 31, days);
        Fill(f[3], 1, 12, months);
        var dow = new bool[8];
        Fill(f[4], 0, 7, dow);
        for (var i = 0; i < 7; i++) weekdays[i] = dow[i];
        if (dow[7]) weekdays[0] = true;
        anyDay = f[2] == "*";
        anyWeekday = f[4] == "*";
    }

    public static CronExpression Parse(string expression)
    {
        var fields = expression.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5) throw new FormatException($"A cron expression has 5 fields: '{expression}'.");
        return new CronExpression(fields);
    }

    public bool Matches(DateTime time)
    {
        if (!minutes[time.Minute] || !hours[time.Hour] || !months[time.Month]) return false;
        var dayMatch = lastDay ? time.Day == DateTime.DaysInMonth(time.Year, time.Month) : days[time.Day];
        var weekdayMatch = weekdays[(int)time.DayOfWeek];
        if (anyDay && anyWeekday) return true;
        if (anyDay) return weekdayMatch;
        if (anyWeekday) return dayMatch;
        return dayMatch || weekdayMatch;
    }

    static void Fill(string field, int min, int max, bool[] target)
    {
        foreach (var part in field.Split(','))
        {
            var step = 1;
            var range = part;
            if (part.Split('/') is [var r, var s])
            {
                range = r;
                if (!int.TryParse(s, out step) || step <= 0) throw new FormatException($"Invalid step in cron field '{field}'.");
            }
            int from, to;
            if (range == "*") (from, to) = (min, max);
            else if (range.Split('-') is [var a, var b]) (from, to) = (Number(a), Number(b));
            else (from, to) = (Number(range), part.Contains('/') ? max : Number(range));
            if (from > to) throw new FormatException($"Invalid range in cron field '{field}'.");
            for (var i = from; i <= to; i += step) target[i] = true;
        }

        int Number(string value) =>
            int.TryParse(value, out var n) && n >= min && n <= max ? n : throw new FormatException($"'{value}' is out of range {min}-{max} in cron field '{field}'.");
    }
}
