using System.IO.Pipes;
using System.Text;

using Serilog.Sinks.NamedPipe.Reader;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeReaderConnectedPipeTests
{
    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_FromAConnectedPipe_ShouldEndWhenItClosesAndLeaveThePipeToTheCaller()
    {
        var pipeName = GeneratePipeName();
        await using var server = CreateServer(pipeName);

        //The same server pipe serves a second client, which it couldn't if the reader had disposed of it
        foreach (var message in new[] { "first", "second" }) {
            await using var client = await ConnectClientAsync(server, pipeName);
            await client.WriteAsync(Encoding.UTF8.GetBytes($"{message}\nunfinished"), Token);
            await client.DisposeAsync();

            var lines = new List<string>();
            await foreach (var line in NamedPipeAsyncReader.ReadAllLinesAsync(server, cancellationToken: Token)) {
                lines.Add(line);
            }

            Assert.Equal([message, "unfinished"], lines);
            server.Disconnect();
        }
    }


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLogEvents_FromAConnectedPipe_ShouldSkipBadLinesAndEndWhenItCloses()
    {
        var skipped = new List<SkippedLineReason>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 100, OnLineSkipped = x => skipped.Add(x.Reason) };
        var pipeName = GeneratePipeName();
        await using var server = CreateServer(pipeName);
        await using var client = await ConnectClientAsync(server, pipeName);
        await client.WriteAsync(Encoding.UTF8.GetBytes(
            $$"""
            not a log event
            {{new string('x', 101)}}
            {"@t":"2026-01-01T00:00:00Z","@mt":"hello"}

            """), Token);
        await client.DisposeAsync();

        var messages = new List<string>();
        await foreach (var logEvent in NamedPipeAsyncReader.ReadAllLogEventsAsync(server, null, options, Token)) {
            messages.Add(logEvent.RenderMessage());
        }

        Assert.Equal(["hello"], messages);
        Assert.Equal([SkippedLineReason.NotLogEvent, SkippedLineReason.TooLong], skipped);
    }


    private static NamedPipeServerStream CreateServer(string pipeName)
        => new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);


    private static async Task<NamedPipeClientStream> ConnectClientAsync(NamedPipeServerStream server, string pipeName)
    {
        var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accepting = server.WaitForConnectionAsync(Token);
        await client.ConnectAsync(Token);
        await accepting;
        return client;
    }


    private static string GeneratePipeName()
        => @$"Serilog.Sinks.NamedPipe.Tests\{Guid.NewGuid()}";


    private static CancellationToken Token => TestContext.Current.CancellationToken;


    //Only a guard which fails a hung test; no test depends on how long anything takes
    private const int HungTestTimeout = 30_000;
}
