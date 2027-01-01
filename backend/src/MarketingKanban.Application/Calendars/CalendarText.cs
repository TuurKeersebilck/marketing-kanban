using System.Globalization;
using System.Text;

namespace MarketingKanban.Application.Calendars;

/// <param name="Id">Stays the same for a ticket, so a calendar moves its event instead of adding one.</param>
public sealed record CalendarDay(Guid Id, string Title, DateOnly Date);

/// <summary>All-day events as iCalendar text (RFC 5545), with nothing in them but a title and a date.</summary>
public static class CalendarText
{
    public static string Of(string name, IEnumerable<CalendarDay> days, DateTimeOffset now)
    {
        var text = new StringBuilder();
        void Line(string line) => Fold(text, line);

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Marketing Kanban//Calendar feed//EN");
        Line("METHOD:PUBLISH");
        Line("NAME:" + Escape(name));
        Line("X-WR-CALNAME:" + Escape(name)); // the same, as Google, Outlook and Apple know it
        Line("REFRESH-INTERVAL;VALUE=DURATION:PT1H"); // a wish: each calendar decides itself
        Line("X-PUBLISHED-TTL:PT1H");
        var stamp = now.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var empty = true;
        foreach (var day in days)
        {
            empty = false;
            Line("BEGIN:VEVENT");
            Line($"UID:{day.Id}");
            Line("DTSTAMP:" + stamp);
            Line("DTSTART;VALUE=DATE:" + Day(day.Date));
            if (day.Date < DateOnly.MaxValue) // without an end it is that one day too
                Line("DTEND;VALUE=DATE:" + Day(day.Date.AddDays(1))); // the first day after it
            Line("SUMMARY:" + Escape(day.Title));
            Line("TRANSP:TRANSPARENT"); // a deadline doesn't make the day busy
            Line("END:VEVENT");
        }
        if (empty)
            foreach (var line in Something)
                Line(line);
        Line("END:VCALENDAR");
        return text.ToString();
    }

    /// <summary>A calendar with nothing in it isn't valid, and could be refused when its address is added. A time zone shows nowhere.</summary>
    private static readonly string[] Something =
    [
        "BEGIN:VTIMEZONE", "TZID:Etc/UTC", "BEGIN:STANDARD", "DTSTART:19700101T000000", "TZOFFSETFROM:+0000", "TZOFFSETTO:+0000", "END:STANDARD", "END:VTIMEZONE",
    ];

    private static string Day(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    /// <summary>A line break would end the line and start another property: whatever is in a title, it stays one line.</summary>
    private static string Escape(string text)
    {
        var escaped = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or ';' or ',')
                escaped.Append('\\');
            escaped.Append(char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c);
        }
        return escaped.ToString();
    }

    /// <summary>At most 75 bytes on a line, never cutting a character in two; the rest goes on after a space.</summary>
    private static void Fold(StringBuilder text, string line)
    {
        var bytes = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 75)
            {
                text.Append("\r\n ");
                bytes = 1;
            }
            text.Append(rune.ToString());
            bytes += rune.Utf8SequenceLength;
        }
        text.Append("\r\n");
    }
}
