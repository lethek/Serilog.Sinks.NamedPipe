using System.IO.Pipes;
using System.Text;

using Serilog.Events;
using Serilog.Sinks.NamedPipe.Reader;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeReaderTests
{
    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLogEvents_AfterAMalformedLine_ShouldReadTheNextEvent()
    {
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var events = NamedPipeAsyncReader
            .ReadAllLogEventsAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: Token)
            .GetAsyncEnumerator(Token);

        var next = events.MoveNextAsync();
        await peer.WaitForConnectionAsync(Token);
        await WriteAsync(peer, "this is not a log event\n" + Clef("after"));

        Assert.True(await next);
        Assert.Equal("after", events.Current.RenderMessage());
    }


    [Theory(Timeout = HungTestTimeout)]
    [InlineData("\n")]
    [InlineData("\r")]
    [InlineData("\r\n")]
    public async Task ReadAllLines_ShouldSplitOnEachKindOfLineEnding(string ending)
        => Assert.Equal(
            ["one", "", "two", "last"],
            await ReadLinesAsync(Encoding.UTF8.GetBytes($"one{ending}{ending}two{ending}last"))
        );


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_WithEncodingThatHasAPreamble_ShouldNotReturnThePreamble()
        => Assert.Equal(
            ["héllo"],
            await ReadLinesAsync([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("héllo\n")], Encoding.UTF8)
        );


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_WhenWritesSplitCharactersAndLineEndings_ShouldReassembleThem()
    {
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: Token)
            .GetAsyncEnumerator(Token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(Token);

        //"é" is split between the first two writes, and "\r\n" between the last two
        var bytes = Encoding.UTF8.GetBytes("a\nhé\r\nb\n");
        await peer.WriteAsync(bytes.AsMemory(0, 4), Token);
        Assert.True(await next);
        Assert.Equal("a", lines.Current);

        next = lines.MoveNextAsync();
        await peer.WriteAsync(bytes.AsMemory(4, 2), Token);
        Assert.True(await next);
        Assert.Equal("hé", lines.Current);

        next = lines.MoveNextAsync();
        await peer.WriteAsync(bytes.AsMemory(6), Token);
        Assert.True(await next);
        Assert.Equal("b", lines.Current);
    }


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLogEvents_ShouldReportAMalformedLineWithItsTextAndError()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = skipped.Add };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var events = NamedPipeAsyncReader
            .ReadAllLogEventsAsync(NamedPipeFactories.DefaultClientFactory(pipeName), null, options, Token)
            .GetAsyncEnumerator(Token);

        var next = events.MoveNextAsync();
        await peer.WaitForConnectionAsync(Token);
        await WriteAsync(peer, "{not json}\n" + Clef("after"));

        Assert.True(await next);
        Assert.Equal("after", events.Current.RenderMessage());
        var line = Assert.Single(skipped);
        Assert.Equal(SkippedLineReason.NotLogEvent, line.Reason);
        Assert.Equal("{not json}", line.Text);
        Assert.NotNull(line.Exception);
    }


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_ShouldSkipOnlyLinesOverTheLimitAndReportThemWithoutTheirText()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = skipped.Add };

        //Eight characters of two bytes each are within the limit, which counts characters
        var lines = await ReadLinesAsync(Encoding.UTF8.GetBytes("éééééééé\n123456789\r\nnot json\n123456789"), options: options);

        Assert.Equal(["éééééééé", "not json"], lines);
        Assert.Equal(2, skipped.Count);
        Assert.All(skipped, x => {
            Assert.Equal(SkippedLineReason.TooLong, x.Reason);
            Assert.Null(x.Text);
            Assert.Null(x.Exception);
        });
    }


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_ShouldReportALineOverTheLimitBeforeItEnds()
    {
        var reported = new TaskCompletionSource<SkippedLineReason>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = x => reported.SetResult(x.Reason) };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), null, options, Token)
            .GetAsyncEnumerator(Token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(Token);
        await WriteAsync(peer, "123456789");

        Assert.Equal(SkippedLineReason.TooLong, await reported.Task.WaitAsync(Token));

        await WriteAsync(peer, "rest of it\nok\n");
        Assert.True(await next);
        Assert.Equal("ok", lines.Current);
    }


    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_WhenTheSkippedLineCallbackThrows_ShouldThrowToTheCaller()
    {
        var options = new NamedPipeReaderOptions {
            MaxLineLength = 8,
            OnLineSkipped = _ => throw new InvalidDataException("disconnect this peer"),
        };

        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            () => ReadLinesAsync(Encoding.UTF8.GetBytes("123456789\n"), options: options)
        );

        Assert.Equal("disconnect this peer", exception.Message);
    }


#pragma warning disable CA1416
    [Fact(Timeout = HungTestTimeout)]
    [SupportedOS(SupportedOS.Windows)]
    public async Task ReadAllLines_InMessageMode_ShouldSkipAMessageOverTheLimitAndReadTheNext()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = skipped.Add };
        var pipeName = GeneratePipeName();
        await using var peer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        var factory = NamedPipeFactories.CreateFactory(
            () => new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous),
            async (client, cancellationToken) => {
                await client.ConnectAsync(cancellationToken);
                client.ReadMode = PipeTransmissionMode.Message;
            }
        );
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(factory, null, options, Token)
            .GetAsyncEnumerator(Token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(Token);
        //Longer than the reader's buffer, so that it arrives in several reads
        var writing = Task.Run(async () => {
            await WriteAsync(peer, new string('x', 64 * 1024));
            await WriteAsync(peer, "ok");
        }, Token);

        Assert.True(await next);
        Assert.Equal("ok", lines.Current);
        Assert.Equal(SkippedLineReason.TooLong, Assert.Single(skipped).Reason);
        await writing;
    }
#pragma warning restore CA1416


    /// <summary>Writes the bytes to a peer which then closes the pipe, and returns the lines read before the reader reconnects.</summary>
    private static async Task<List<string>> ReadLinesAsync(byte[] bytes, Encoding? encoding = null, NamedPipeReaderOptions? options = null)
    {
        var pipeName = GeneratePipeName();
        var peer = CreatePeer(pipeName);
        var connect = NamedPipeFactories.DefaultClientFactory(pipeName);
        var connections = 0;
        using var reconnecting = CancellationTokenSource.CreateLinkedTokenSource(Token);

        //The reader asks for a second pipe once it has finished with the first, which ends the enumeration
        ValueTask<PipeStream> Factory(CancellationToken cancellationToken)
        {
            if (++connections > 1) {
                reconnecting.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return connect(cancellationToken);
        }

        var lines = new List<string>();
        var reading = Task.Run(async () => {
            try {
                await foreach (var line in NamedPipeAsyncReader.ReadAllLinesAsync(Factory, encoding, options ?? new(), reconnecting.Token)) {
                    lines.Add(line);
                }
            } catch (OperationCanceledException) when (reconnecting.IsCancellationRequested) {
            }
        }, Token);

        await using (peer) {
            await peer.WaitForConnectionAsync(Token);
            await peer.WriteAsync(bytes, Token);
        }

        await reading;
        return lines;
    }


    private static NamedPipeServerStream CreatePeer(string pipeName)
        => new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);


    private static ValueTask WriteAsync(PipeStream peer, string text)
        => peer.WriteAsync(Encoding.UTF8.GetBytes(text), Token);


    private static string Clef(string message)
        => $$"""{"@t":"2026-01-01T00:00:00Z","@mt":"{{message}}"}""" + "\n";


    private static string GeneratePipeName()
        => @$"Serilog.Sinks.NamedPipe.Tests\{Guid.NewGuid()}";


    private static CancellationToken Token => TestContext.Current.CancellationToken;


    //Only a guard which fails a hung test; no test depends on how long anything takes
    private const int HungTestTimeout = 30_000;
}
