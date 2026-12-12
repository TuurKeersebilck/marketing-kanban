namespace MarketingKanban.Domain;

public enum RecurrenceFrequency
{
    Daily,
    Weekly,
    Monthly,
    Yearly,
}

/// <summary>A set of weekdays, for weekly rules. Stored as these bits.</summary>
[Flags]
public enum Weekdays
{
    None = 0,
    Monday = 1,
    Tuesday = 2,
    Wednesday = 4,
    Thursday = 8,
    Friday = 16,
    Saturday = 32,
    Sunday = 64,
}

/// <summary>
/// When a recurring ticket is due (business-rules#Recurring tickets): every <see cref="Interval"/> days,
/// weeks (on <see cref="Weekdays"/>), months (on <see cref="MonthDay"/>, clamped to the month's end) or
/// years (on the start date's day, 29 Feb → 28 Feb), counted from <see cref="StartDate"/>, never after
/// <see cref="EndDate"/>. Dates are calendar dates in the workspace timezone.
/// </summary>
public sealed record RecurrenceRule(
    RecurrenceFrequency Frequency, int Interval, Weekdays Weekdays, int? MonthDay, DateOnly StartDate, DateOnly? EndDate);

public static class Recurrence
{
    public const int MaxInterval = 99;

    /// <summary>The hour (workspace time) occurrences are created at.</summary>
    public static readonly TimeOnly RunTime = new(6, 0);

    public static Weekdays Of(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => Weekdays.Monday,
        DayOfWeek.Tuesday => Weekdays.Tuesday,
        DayOfWeek.Wednesday => Weekdays.Wednesday,
        DayOfWeek.Thursday => Weekdays.Thursday,
        DayOfWeek.Friday => Weekdays.Friday,
        DayOfWeek.Saturday => Weekdays.Saturday,
        _ => Weekdays.Sunday,
    };

    /// <summary>Monday first, as the UI lists them.</summary>
    public static IReadOnlyList<DayOfWeek> Days(Weekdays days) =>
        new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday }
            .Where(d => days.HasFlag(Of(d))).ToList();

    /// <summary>What is wrong with the rule, by field name; empty when it is valid.</summary>
    public static Dictionary<string, string[]> Validate(RecurrenceRule rule)
    {
        var errors = new Dictionary<string, string[]>();
        if (!Enum.IsDefined(rule.Frequency))
            errors["frequency"] = ["Choose how often it repeats."];
        if (rule.Interval is < 1 or > MaxInterval)
            errors["interval"] = [$"Repeat every 1 to {MaxInterval}."];
        if (rule.Frequency == RecurrenceFrequency.Weekly && (rule.Weekdays == Weekdays.None || ((int)rule.Weekdays & ~127) != 0))
            errors["weekdays"] = ["Choose at least one day."];
        if (rule.Frequency == RecurrenceFrequency.Monthly && rule.MonthDay is not (>= 1 and <= 31))
            errors["monthDay"] = ["Choose a day from 1 to 31."];
        if (rule.EndDate < rule.StartDate)
            errors["endDate"] = ["The end date can't be before the start date."];
        return errors;
    }

    /// <summary>The first occurrence on or after <paramref name="onOrAfter"/>; null when the rule has ended by then.</summary>
    public static DateOnly? NextOccurrence(RecurrenceRule rule, DateOnly onOrAfter)
    {
        var from = onOrAfter > rule.StartDate ? onOrAfter : rule.StartDate;
        if (rule.EndDate is { } end && from > end)
            return null;
        var n = Math.Max(1, rule.Interval);
        DateOnly next = rule.Frequency switch
        {
            RecurrenceFrequency.Daily => NextDaily(rule.StartDate, from, n),
            RecurrenceFrequency.Weekly => NextWeekly(rule.StartDate, from, n, rule.Weekdays == Weekdays.None ? Of(rule.StartDate.DayOfWeek) : rule.Weekdays),
            RecurrenceFrequency.Monthly => NextMonthly(rule.StartDate, from, n, rule.MonthDay ?? rule.StartDate.Day),
            _ => NextYearly(rule.StartDate, from, n),
        };
        return rule.EndDate is { } last && next > last ? null : next;
    }

    /// <summary>The moment (UTC) an occurrence on <paramref name="date"/> is due: <see cref="RunTime"/> in <paramref name="zone"/>.</summary>
    public static DateTimeOffset RunAt(DateOnly date, TimeZoneInfo zone)
    {
        // DST changes happen at night in the zones we support, so 06:00 always exists exactly once.
        var local = date.ToDateTime(RunTime);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }

    private static DateOnly NextDaily(DateOnly start, DateOnly from, int n)
    {
        var steps = (from.DayNumber - start.DayNumber + n - 1) / n;
        return start.AddDays(steps * n);
    }

    private static DateOnly WeekOf(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    private static DateOnly NextWeekly(DateOnly start, DateOnly from, int n, Weekdays days)
    {
        var firstWeek = WeekOf(start);
        // One full cycle of n weeks always holds a match.
        for (var d = from; d <= from.AddDays(7 * n + 7); d = d.AddDays(1))
        {
            var week = (WeekOf(d).DayNumber - firstWeek.DayNumber) / 7;
            if (week % n == 0 && days.HasFlag(Of(d.DayOfWeek)))
                return d;
        }
        throw new InvalidOperationException("Unreachable: a weekly rule with days always has a next date.");
    }

    private static DateOnly Clamped(int year, int month, int day) => new(year, month, Math.Min(day, DateTime.DaysInMonth(year, month)));

    private static DateOnly NextMonthly(DateOnly start, DateOnly from, int n, int day)
    {
        var index = (from.Year - start.Year) * 12 + from.Month - start.Month;
        index = (index + n - 1) / n * n;
        while (true)
        {
            var month = start.AddMonths(index);
            var candidate = Clamped(month.Year, month.Month, day);
            if (candidate >= from)
                return candidate;
            index += n;
        }
    }

    private static DateOnly NextYearly(DateOnly start, DateOnly from, int n)
    {
        var index = (from.Year - start.Year + n - 1) / n * n;
        while (true)
        {
            var candidate = Clamped(start.Year + index, start.Month, start.Day);
            if (candidate >= from)
                return candidate;
            index += n;
        }
    }
}
