using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;


namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>Flushes the output after each event. For the event whose text is "unformattable", it flushes part of it and then throws.</summary>
internal sealed class FlushingFormatter : ITextFormatter
{
    public void Format(LogEvent logEvent, TextWriter output)
    {
        if (logEvent.MessageTemplate.Text == "unformattable") {
            output.Write("partial");
            output.Flush();
            throw new FormatException("Cannot format");
        }
        _inner.Format(logEvent, output);
        output.Flush();
    }


    private readonly CompactJsonFormatter _inner = new();
}
