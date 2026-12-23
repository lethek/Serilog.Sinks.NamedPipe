using System.IO.Pipes;

using Serilog.Events;
using Serilog.Formatting.Compact.Reader;
using Serilog.Parsing;


namespace Serilog.Sinks.NamedPipe.Tests;

internal static class TestSupport
{
    /// <summary>Only guards against a hung test.</summary>
    public const int GuardMilliseconds = 10_000;


    public static CancellationToken TestCancellationToken => TestContext.Current!.Execution.CancellationToken;


    public static string GeneratePipeName()
        => @$"Serilog.Sinks.NamedPipe.Tests\{Guid.NewGuid()}";


    public static LogEvent CreateEvent(string text)
        => new(DateTimeOffset.MaxValue, LogEventLevel.Error, null, new MessageTemplate(text, [new TextToken(text)]), []);


    public static string Render(string clef)
        => LogEventReader.ReadFromString(clef).RenderMessage();


    public static async Task<NamedPipeClientStream> ConnectClientAsync(NamedPipeServerStream server, string pipeName)
    {
        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accepting = server.WaitForConnectionAsync(TestCancellationToken);
        await client.ConnectAsync(TestCancellationToken);
        await accepting;
        return client;
    }


    public static async Task<string> ReadEventAsync(TextReader reader)
        => Render(await reader.ReadLineAsync(TestCancellationToken) ?? throw new EndOfStreamException());


    /// <summary>A factory which never connects.</summary>
    public static async ValueTask<PipeStream> WaitForeverAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new IOException("Unreachable");
    }
}
