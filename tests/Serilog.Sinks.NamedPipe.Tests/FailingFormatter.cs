using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;


namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>Writes part of the event whose text is "unformattable", then throws.</summary>
internal sealed class FailingFormatter : ITextFormatter
{
    public void Format(LogEvent logEvent, TextWriter output)
    {
        if (logEvent.MessageTemplate.Text == "unformattable") {
            output.Write("partial");
            throw new FormatException("Cannot format");
        }
        _inner.Format(logEvent, output);
    }


    private readonly CompactJsonFormatter _inner = new();
}
