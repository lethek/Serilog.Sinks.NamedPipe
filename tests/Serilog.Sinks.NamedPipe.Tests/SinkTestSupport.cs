using Serilog.Events;
using Serilog.Formatting.Compact.Reader;
using Serilog.Parsing;


namespace Serilog.Sinks.NamedPipe.Tests;

internal static class SinkTestSupport
{
    /// <summary>Only guards against a hung test.</summary>
    public const int GuardMilliseconds = 10_000;


    public static CancellationToken TestCancellationToken => TestContext.Current.CancellationToken;


    public static LogEvent CreateEvent(string text)
        => new(DateTimeOffset.MaxValue, LogEventLevel.Error, null, new MessageTemplate(text, [new TextToken(text)]), []);


    public static string Render(string clef)
    {
        using var text = new StringReader(clef);
        Assert.True(new LogEventReader(text).TryRead(out var logEvent));
        return logEvent!.RenderMessage();
    }
}
