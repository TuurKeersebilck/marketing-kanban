using Serilog.Core;
using Serilog.Events;

namespace MarketingKanban.Api.Configuration;

/// <summary>
/// Values in log lines come partly from outside (paths, names, Origin). The console shows them raw, so a line
/// break in one could fake a whole log line: control characters become spaces.
/// </summary>
public sealed class OneLineLogValues : ILogEventEnricher
{
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
    {
        foreach (var (name, value) in logEvent.Properties.ToList())
            if (value is ScalarValue { Value: string text } && text.Any(char.IsControl))
                logEvent.AddOrUpdateProperty(new LogEventProperty(name,
                    new ScalarValue(new string(text.Select(c => char.IsControl(c) ? ' ' : c).ToArray()))));
    }
}
