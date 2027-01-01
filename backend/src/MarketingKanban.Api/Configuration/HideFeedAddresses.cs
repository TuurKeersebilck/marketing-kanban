using System.Text.RegularExpressions;
using MarketingKanban.Application.Calendars;
using Serilog.Core;
using Serilog.Events;

namespace MarketingKanban.Api.Configuration;

/// <summary>
/// Whoever has the address of a calendar feed (#260) can read it, and the address is in every request for it: in log lines
/// only the part before the secret is left. nginx writes no line for it at all.
/// </summary>
public sealed partial class HideFeedAddresses : ILogEventEnricher
{
    [GeneratedRegex("(?<=" + CalendarFeedService.Path + @")[^\s?""]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Secret();

    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var (name, value) in logEvent.Properties.ToList())
            if (value is ScalarValue { Value: { } scalar } && scalar.ToString() is { } text && Secret().IsMatch(text))
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(Secret().Replace(text, "***"))));
    }
}
