using MarketingKanban.Domain;

namespace MarketingKanban.Tests.Recurring;

/// <summary>business-rules#Recurring tickets: the pure next-occurrence rule.</summary>
public class RecurrenceTests
{
    private static DateOnly D(string s) => DateOnly.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static RecurrenceRule Rule(RecurrenceFrequency f, int n, string start, string? end = null, Weekdays days = Weekdays.None, int? monthDay = null) =>
        new(f, n, days, monthDay, D(start), end is null ? null : D(end));

    public static TheoryData<string, RecurrenceRule, string, string?> Cases => new()
    {
        // name, rule, on or after, expected
        { "daily: the start itself", Rule(RecurrenceFrequency.Daily, 1, "2026-01-01"), "2026-01-01", "2026-01-01" },
        { "daily: never before the start", Rule(RecurrenceFrequency.Daily, 1, "2026-01-01"), "2025-12-01", "2026-01-01" },
        { "every 2 days: between two", Rule(RecurrenceFrequency.Daily, 2, "2026-01-01"), "2026-01-02", "2026-01-03" },
        { "every 2 days: on one", Rule(RecurrenceFrequency.Daily, 2, "2026-01-01"), "2026-01-03", "2026-01-03" },
        { "every 7 days over the March DST change", Rule(RecurrenceFrequency.Daily, 7, "2026-03-25"), "2026-03-26", "2026-04-01" },
        { "every 3 days over a leap day", Rule(RecurrenceFrequency.Daily, 3, "2028-02-27"), "2028-02-28", "2028-03-01" },
        { "weekly Mon+Wed: next Wed", Rule(RecurrenceFrequency.Weekly, 1, "2026-12-07", days: Weekdays.Monday | Weekdays.Wednesday), "2026-12-08", "2026-12-09" },
        { "weekly Mon+Wed: next week's Mon", Rule(RecurrenceFrequency.Weekly, 1, "2026-12-07", days: Weekdays.Monday | Weekdays.Wednesday), "2026-12-10", "2026-12-14" },
        { "every 2 weeks Mon: skips a week", Rule(RecurrenceFrequency.Weekly, 2, "2026-12-07", days: Weekdays.Monday), "2026-12-08", "2026-12-21" },
        { "every 2 weeks Fri from a Wed: same week first", Rule(RecurrenceFrequency.Weekly, 2, "2026-12-09", days: Weekdays.Friday), "2026-12-09", "2026-12-11" },
        { "every 2 weeks Fri from a Wed: then two weeks on", Rule(RecurrenceFrequency.Weekly, 2, "2026-12-09", days: Weekdays.Friday), "2026-12-12", "2026-12-25" },
        { "every 2 weeks: Sunday ends the week", Rule(RecurrenceFrequency.Weekly, 2, "2026-12-07", days: Weekdays.Sunday), "2026-12-07", "2026-12-13" },
        { "every 2 weeks Sun: the next cycle", Rule(RecurrenceFrequency.Weekly, 2, "2026-12-07", days: Weekdays.Sunday), "2026-12-14", "2026-12-27" },
        { "weekly over New Year", Rule(RecurrenceFrequency.Weekly, 1, "2026-12-28", days: Weekdays.Thursday), "2027-01-02", "2027-01-07" },
        { "monthly on the 31st: February", Rule(RecurrenceFrequency.Monthly, 1, "2026-01-31", monthDay: 31), "2026-02-01", "2026-02-28" },
        { "monthly on the 31st: leap February", Rule(RecurrenceFrequency.Monthly, 1, "2028-01-31", monthDay: 31), "2028-02-01", "2028-02-29" },
        { "monthly on the 31st: April has 30", Rule(RecurrenceFrequency.Monthly, 1, "2026-01-31", monthDay: 31), "2026-04-01", "2026-04-30" },
        { "monthly on the 31st: back to 31", Rule(RecurrenceFrequency.Monthly, 1, "2026-01-31", monthDay: 31), "2026-05-01", "2026-05-31" },
        { "monthly: the day before the start doesn't count", Rule(RecurrenceFrequency.Monthly, 1, "2026-01-20", monthDay: 15), "2026-01-20", "2026-02-15" },
        { "every 3 months", Rule(RecurrenceFrequency.Monthly, 3, "2026-01-01", monthDay: 1), "2026-01-02", "2026-04-01" },
        { "every 2 months over a year end", Rule(RecurrenceFrequency.Monthly, 2, "2026-11-10", monthDay: 10), "2026-11-11", "2027-01-10" },
        { "yearly from 29 Feb: 28 Feb", Rule(RecurrenceFrequency.Yearly, 1, "2028-02-29"), "2029-01-01", "2029-02-28" },
        { "yearly from 29 Feb: a leap year again", Rule(RecurrenceFrequency.Yearly, 1, "2028-02-29"), "2032-01-01", "2032-02-29" },
        { "every 2 years", Rule(RecurrenceFrequency.Yearly, 2, "2026-06-15"), "2026-06-16", "2028-06-15" },
        { "end date: the last one", Rule(RecurrenceFrequency.Daily, 1, "2026-01-01", "2026-01-05"), "2026-01-05", "2026-01-05" },
        { "end date: after it, nothing", Rule(RecurrenceFrequency.Daily, 1, "2026-01-01", "2026-01-05"), "2026-01-06", null },
        { "end date: the next one would be after it", Rule(RecurrenceFrequency.Weekly, 1, "2026-12-07", "2026-12-10", Weekdays.Monday), "2026-12-08", null },
        { "end date on the start day", Rule(RecurrenceFrequency.Monthly, 1, "2026-03-31", "2026-03-31", monthDay: 31), "2026-01-01", "2026-03-31" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Next_occurrence(string name, RecurrenceRule rule, string onOrAfter, string? expected)
    {
        Assert.True(Recurrence.NextOccurrence(rule, D(onOrAfter)) == (expected is null ? null : D(expected)), name);
    }

    [Fact]
    public void Walking_a_monthly_rule_lands_on_every_month_end()
    {
        var rule = Rule(RecurrenceFrequency.Monthly, 1, "2027-01-31", monthDay: 31);
        var dates = new List<DateOnly>();
        for (var d = Recurrence.NextOccurrence(rule, rule.StartDate); d is { } date && dates.Count < 12; d = Recurrence.NextOccurrence(rule, date.AddDays(1)))
            dates.Add(date);
        Assert.Equal(Enumerable.Range(1, 12).Select(m => new DateOnly(2027, m, DateTime.DaysInMonth(2027, m))), dates);
    }

    public static TheoryData<string, string> RunTimes => new()
    {
        // date (Brussels), 06:00 there in UTC
        { "2026-03-28", "2026-03-28T05:00:00Z" }, // winter time, UTC+1
        { "2026-03-29", "2026-03-29T04:00:00Z" }, // the night the clocks go forward
        { "2026-10-24", "2026-10-24T04:00:00Z" }, // summer time, UTC+2
        { "2026-10-25", "2026-10-25T05:00:00Z" }, // the night the clocks go back
    };

    [Theory]
    [MemberData(nameof(RunTimes))]
    public void Occurrences_run_at_six_in_the_workspace_timezone(string date, string utc)
    {
        var brussels = TimeZoneInfo.FindSystemTimeZoneById("Europe/Brussels");
        Assert.Equal(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture), Recurrence.RunAt(D(date), brussels));
    }

    [Theory]
    [InlineData(RecurrenceFrequency.Weekly, 1, Weekdays.None, null, "weekdays")]
    [InlineData(RecurrenceFrequency.Monthly, 1, Weekdays.None, 0, "monthDay")]
    [InlineData(RecurrenceFrequency.Monthly, 1, Weekdays.None, 32, "monthDay")]
    [InlineData(RecurrenceFrequency.Daily, 0, Weekdays.None, null, "interval")]
    [InlineData(RecurrenceFrequency.Daily, 100, Weekdays.None, null, "interval")]
    [InlineData((RecurrenceFrequency)9, 1, Weekdays.None, null, "frequency")]
    public void Invalid_rules_say_which_field(RecurrenceFrequency f, int n, Weekdays days, int? monthDay, string field)
    {
        Assert.Contains(field, Recurrence.Validate(new RecurrenceRule(f, n, days, monthDay, D("2026-01-01"), null)).Keys);
    }

    [Fact]
    public void The_end_date_cant_be_before_the_start()
    {
        Assert.Contains("endDate", Recurrence.Validate(Rule(RecurrenceFrequency.Daily, 1, "2026-01-05", "2026-01-04")).Keys);
        Assert.Empty(Recurrence.Validate(Rule(RecurrenceFrequency.Daily, 1, "2026-01-05", "2026-01-05")));
    }
}
