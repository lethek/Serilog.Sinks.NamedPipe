using System.IO.Pipes;
using System.Text;

using Serilog.Events;
using Serilog.Sinks.NamedPipe.Reader;

using TUnit.Assertions.Enums;

using static Serilog.Sinks.NamedPipe.Tests.TestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

//The memory test measures the whole process's heap, so these tests must run alone
[NotInParallel]
public class NamedPipeAsyncReaderTests
{
    #region Log events

    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLogEvents_AfterAMalformedLine_ShouldReadTheNextEvent()
    {
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var events = NamedPipeAsyncReader
            .ReadAllLogEventsAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = events.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await WriteAsync(peer, "this is not a log event\n" + Clef("after"));

        await Assert.That(await next).IsTrue();
        await Assert.That(events.Current.RenderMessage()).IsEqualTo("after");
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLogEvents_ShouldReportAMalformedLineWithItsTextAndError()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = skipped.Add };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var events = NamedPipeAsyncReader
            .ReadAllLogEventsAsync(NamedPipeFactories.DefaultClientFactory(pipeName), null, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = events.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await WriteAsync(peer, "{not json}\n" + Clef("after"));

        await Assert.That(await next).IsTrue();
        await Assert.That(events.Current.RenderMessage()).IsEqualTo("after");
        var line = await Assert.That(skipped).HasSingleItem();
        await Assert.That(line.Reason).IsEqualTo(SkippedLineReason.NotLogEvent);
        await Assert.That(line.Text).IsEqualTo("{not json}");
        await Assert.That(line.Exception).IsNotNull();
    }

    #endregion


    #region Lines

    [Test, Timeout(HungTestTimeout)]
    [Arguments("\n")]
    [Arguments("\r")]
    [Arguments("\r\n")]
    public async Task ReadAllLines_ShouldSplitOnEachKindOfLineEnding(string ending)
        => await Assert.That(await ReadLinesAsync(Encoding.UTF8.GetBytes($"one{ending}{ending}two{ending}last")))
            .IsEquivalentTo(["one", "", "two", "last"], CollectionOrdering.Matching);


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WithEncodingThatHasAPreamble_ShouldNotReturnThePreamble()
        => await Assert.That(await ReadLinesAsync([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("héllo\n")], Encoding.UTF8))
            .IsEquivalentTo(["héllo"], CollectionOrdering.Matching);


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WhenWritesSplitCharactersAndLineEndings_ShouldReassembleThem()
    {
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);

        //"é" is split between the first two writes, and "\r\n" between the last two
        var bytes = Encoding.UTF8.GetBytes("a\nhé\r\nb\n");
        await peer.WriteAsync(bytes.AsMemory(0, 4), TestCancellationToken);
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("a");

        next = lines.MoveNextAsync();
        await peer.WriteAsync(bytes.AsMemory(4, 2), TestCancellationToken);
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("hé");

        next = lines.MoveNextAsync();
        await peer.WriteAsync(bytes.AsMemory(6), TestCancellationToken);
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("b");
    }

    #endregion


    #region Skipping lines

    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_ShouldSkipOnlyLinesOverTheLimitAndReportThemWithoutTheirText()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = skipped.Add };

        //Eight characters of two bytes each are within the limit, which counts characters
        var lines = await ReadLinesAsync(Encoding.UTF8.GetBytes("éééééééé\n123456789\r\nnot json\n123456789"), options: options);

        await Assert.That(lines).IsEquivalentTo(["éééééééé", "not json"], CollectionOrdering.Matching);
        await Assert.That(skipped.Count).IsEqualTo(2);
        foreach (var x in skipped) {
            await Assert.That(x.Reason).IsEqualTo(SkippedLineReason.TooLong);
            await Assert.That(x.Text).IsNull();
            await Assert.That(x.Exception).IsNull();
        }
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_ShouldReportALineOverTheLimitBeforeItEnds()
    {
        var reported = new TaskCompletionSource<SkippedLineReason>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = x => reported.SetResult(x.Reason) };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), null, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await WriteAsync(peer, "123456789");

        await Assert.That(await reported.Task.WaitAsync(TestCancellationToken)).IsEqualTo(SkippedLineReason.TooLong);

        await WriteAsync(peer, "rest of it\nok\n");
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("ok");
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WhenTheSkippedLineCallbackThrows_ShouldThrowToTheCaller()
    {
        var options = new NamedPipeReaderOptions {
            MaxLineLength = 8,
            OnLineSkipped = _ => throw new InvalidDataException("disconnect this peer"),
        };

        var exception = await Assert.ThrowsExactlyAsync<InvalidDataException>(
            () => ReadLinesAsync(Encoding.UTF8.GetBytes("123456789\n"), options: options)
        );

        await Assert.That(exception!.Message).IsEqualTo("disconnect this peer");
    }


    [Test, Timeout(HungTestTimeout)]
    [Arguments("\n", "")]
    [Arguments("the rest", " of the line\n")]
    public async Task ReadAllLines_WithBytesThatAStrictEncodingRejects_ShouldReportThemAndReadTheNextLine(string afterInvalidByte, string beforeNextLine)
    {
        var reported = new TaskCompletionSource<SkippedLine>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new NamedPipeReaderOptions { OnLineSkipped = reported.SetResult };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), StrictUtf8, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await WriteAsync(peer, "first\n");
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("first");

        next = lines.MoveNextAsync();
        byte[] invalid = [0xFF, .. Encoding.UTF8.GetBytes(afterInvalidByte)];
        await peer.WriteAsync(invalid, TestCancellationToken);
        var skipped = await reported.Task.WaitAsync(TestCancellationToken);
        await Assert.That(skipped.Reason).IsEqualTo(SkippedLineReason.InvalidEncoding);
        await Assert.That(skipped.Text).IsNull();
        await Assert.That(skipped.Exception).IsTypeOf<DecoderFallbackException>();

        await WriteAsync(peer, beforeNextLine + "ok\n");
        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("ok");
    }


    [Test, Timeout(HungTestTimeout)]
    [Arguments("\n")]
    [Arguments("\r")]
    [Arguments("\r\n")]
    public async Task ReadAllLines_WithBytesThatAStrictEncodingRejects_ShouldSkipOnlyTheLineTheyAreIn(string ending)
    {
        var skipped = new List<SkippedLineReason>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = x => skipped.Add(x.Reason) };
        byte[] bytes = [.. Encoding.UTF8.GetBytes($"ok0{ending}bad"), 0xFF, .. Encoding.UTF8.GetBytes($"line{ending}ok1{ending}ok2{ending}")];

        var lines = await ReadLinesAsync(bytes, StrictUtf8, options);

        await Assert.That(lines).IsEquivalentTo(["ok0", "ok1", "ok2"], CollectionOrdering.Matching);
        await Assert.That(skipped).IsEquivalentTo([SkippedLineReason.InvalidEncoding], CollectionOrdering.Matching);
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WithBytesThatAStrictMultiByteEncodingRejects_ShouldStayAlignedWithTheLinesAfterThem()
    {
        var encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: true);
        var skipped = new List<SkippedLineReason>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = x => skipped.Add(x.Reason) };
        //A high surrogate with no low surrogate after it
        byte[] bytes = [.. encoding.GetBytes("ok0\n"), 0x00, 0xD8, .. encoding.GetBytes("\nok1\nok2\n")];

        var lines = await ReadLinesAsync(bytes, encoding, options);

        await Assert.That(lines).IsEquivalentTo(["ok0", "ok1", "ok2"], CollectionOrdering.Matching);
        await Assert.That(skipped).IsEquivalentTo([SkippedLineReason.InvalidEncoding], CollectionOrdering.Matching);
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WhenThePipeClosesPartwayThroughACharacter_ShouldMarkTheCutOffCharacter()
    {
        byte[] bytes = [.. Encoding.UTF8.GetBytes("ok\nabc"), 0xE2];

        var lines = await ReadLinesAsync(bytes);

        await Assert.That(lines).IsEquivalentTo(["ok", "abc�"], CollectionOrdering.Matching);
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WhenThePipeClosesPartwayThroughACharacterAStrictEncodingRejects_ShouldSkipTheCutOffLine()
    {
        var skipped = new List<SkippedLineReason>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = x => skipped.Add(x.Reason) };
        byte[] bytes = [.. Encoding.UTF8.GetBytes("ok\nabc"), 0xE2];

        var lines = await ReadLinesAsync(bytes, StrictUtf8, options);

        await Assert.That(lines).IsEquivalentTo(["ok"], CollectionOrdering.Matching);
        await Assert.That(skipped).IsEquivalentTo([SkippedLineReason.InvalidEncoding], CollectionOrdering.Matching);
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLogEvents_WithBytesThatAStrictEncodingRejects_ShouldReadTheNextEvent()
    {
        var reported = new TaskCompletionSource<SkippedLineReason>(TaskCreationOptions.RunContinuationsAsynchronously);
        var options = new NamedPipeReaderOptions { OnLineSkipped = x => reported.SetResult(x.Reason) };
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var events = NamedPipeAsyncReader
            .ReadAllLogEventsAsync(NamedPipeFactories.DefaultClientFactory(pipeName), StrictUtf8, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = events.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await peer.WriteAsync(new byte[] { 0xFF, (byte)'\n' }, TestCancellationToken);
        await Assert.That(await reported.Task.WaitAsync(TestCancellationToken)).IsEqualTo(SkippedLineReason.InvalidEncoding);

        await WriteAsync(peer, Clef("after"));
        await Assert.That(await next).IsTrue();
        await Assert.That(events.Current.RenderMessage()).IsEqualTo("after");
    }

    #endregion


    #region Message mode

#pragma warning disable CA1416
    [Test, Timeout(HungTestTimeout)]
    [RunOn(OS.Windows)]
    public async Task ReadAllLines_InMessageMode_ShouldSkipAMessageOverTheLimitAndReadTheNext()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 8, OnLineSkipped = skipped.Add };
        var pipeName = GeneratePipeName();
        await using var peer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        var factory = NamedPipeFactories.DefaultMessageClientFactory(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(factory, null, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        //Longer than the reader's buffer, so that it arrives in several reads
        var writing = Task.Run(async () => {
            await WriteAsync(peer, new string('x', 64 * 1024));
            await WriteAsync(peer, "ok");
        }, TestCancellationToken);

        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("ok");
        var skippedLine = await Assert.That(skipped).HasSingleItem();
        await Assert.That(skippedLine.Reason).IsEqualTo(SkippedLineReason.TooLong);
        await writing;
    }


    [Test, Timeout(HungTestTimeout)]
    [RunOn(OS.Windows)]
    public async Task ReadAllLines_InMessageMode_ShouldSkipAMessageThatAStrictEncodingRejectsAndReadTheNext()
    {
        var skipped = new List<SkippedLine>();
        var options = new NamedPipeReaderOptions { OnLineSkipped = skipped.Add };
        var pipeName = GeneratePipeName();
        await using var peer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        var factory = NamedPipeFactories.DefaultMessageClientFactory(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(factory, StrictUtf8, options, TestCancellationToken)
            .GetAsyncEnumerator(TestCancellationToken);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(TestCancellationToken);
        await peer.WriteAsync(new byte[] { (byte)'a', 0xFF, (byte)'b' }, TestCancellationToken);
        await WriteAsync(peer, "ok");

        await Assert.That(await next).IsTrue();
        await Assert.That(lines.Current).IsEqualTo("ok");
        var skippedLine = await Assert.That(skipped).HasSingleItem();
        await Assert.That(skippedLine.Reason).IsEqualTo(SkippedLineReason.InvalidEncoding);
    }
#pragma warning restore CA1416

    #endregion


    #region Single connected pipe

    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_FromAConnectedPipe_ShouldEndWhenItClosesAndLeaveThePipeToTheCaller()
    {
        var pipeName = GeneratePipeName();
        await using var server = CreatePeer(pipeName);

        //The same server pipe serves a second client, which it couldn't if the reader had disposed of it
        foreach (var message in new[] { "first", "second" }) {
            await using var client = await ConnectClientAsync(server, pipeName);
            await client.WriteAsync(Encoding.UTF8.GetBytes($"{message}\nunfinished"), TestCancellationToken);
            await client.DisposeAsync();

            var lines = new List<string>();
            await foreach (var line in NamedPipeAsyncReader.ReadAllLinesAsync(server, cancellationToken: TestCancellationToken)) {
                lines.Add(line);
            }

            await Assert.That(lines).IsEquivalentTo([message, "unfinished"], CollectionOrdering.Matching);
            server.Disconnect();
        }
    }


    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLogEvents_FromAConnectedPipe_ShouldSkipBadLinesAndEndWhenItCloses()
    {
        var skipped = new List<SkippedLineReason>();
        var options = new NamedPipeReaderOptions { MaxLineLength = 100, OnLineSkipped = x => skipped.Add(x.Reason) };
        var pipeName = GeneratePipeName();
        await using var server = CreatePeer(pipeName);
        await using var client = await ConnectClientAsync(server, pipeName);
        await client.WriteAsync(Encoding.UTF8.GetBytes(
            $$"""
            not a log event
            {{new string('x', 101)}}
            {"@t":"2026-01-01T00:00:00Z","@mt":"hello"}

            """), TestCancellationToken);
        await client.DisposeAsync();

        var messages = new List<string>();
        await foreach (var logEvent in NamedPipeAsyncReader.ReadAllLogEventsAsync(server, null, options, TestCancellationToken)) {
            messages.Add(logEvent.RenderMessage());
        }

        await Assert.That(messages).IsEquivalentTo(["hello"], CollectionOrdering.Matching);
        await Assert.That(skipped).IsEquivalentTo([SkippedLineReason.NotLogEvent, SkippedLineReason.TooLong], CollectionOrdering.Matching);
    }

    #endregion


    #region Cancellation

    [Test, Timeout(HungTestTimeout)]
    public async Task ReadAllLines_WhenCancellingAnIdleRead_ShouldNotHaveHeldTheCallingThread()
    {
        var token = TestCancellationToken;
        var pipeName = GeneratePipeName();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var peer = CreatePeer(pipeName);
        //Not disposed here: if the read blocks, disposing the busy enumerator would hide the failure
        var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: cancellation.Token)
            .GetAsyncEnumerator(token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(token);
        await peer.WriteAsync("first\n"u8.ToArray(), token);
        await Assert.That(await next).IsTrue();

        //The peer is now idle. Requested on another thread so that a blocking read fails the test instead of hanging it
        var request = Task.Factory.StartNew(() => lines.MoveNextAsync().AsTask(), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var pending = await request.WaitAsync(TimeSpan.FromMilliseconds(BlockedReadGuard), token);
        await Assert.That(pending.IsCompleted).IsFalse();

        await cancellation.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => pending);
        await lines.DisposeAsync();
    }

    #endregion


    #region Memory

    [Test, Timeout(60_000)]
    public async Task ReadAllLines_WithALineFarOverTheLimit_ShouldNotRetainItAndShouldReadTheNextLine()
    {
        var token = TestCancellationToken;
        var pipeName = GeneratePipeName();
        await using var peer = CreatePeer(pipeName);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: token)
            .GetAsyncEnumerator(token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(token);

        var chunk = Encoding.UTF8.GetBytes(new string('x', 64 * 1024));
        var before = GC.GetTotalMemory(forceFullCollection: true);

        //32M characters, which is 64 MB if the reader holds on to them
        for (var i = 0; i < 512; i++) {
            await peer.WriteAsync(chunk, token);
        }

        //The writes only finish once the reader has taken all but the last few buffers' worth, and the line has not ended yet
        var retained = GC.GetTotalMemory(forceFullCollection: true) - before;

        await peer.WriteAsync("\nnext\n"u8.ToArray(), token);

        await Assert.That(await next).IsTrue();
        await Assert.That(retained).IsBetween(long.MinValue, 16 * 1024 * 1024);
        await Assert.That(lines.Current).IsEqualTo("next");
    }

    #endregion


    /// <summary>Writes the bytes to a peer which then closes the pipe, and returns the lines read before the reader reconnects.</summary>
    private static async Task<List<string>> ReadLinesAsync(byte[] bytes, Encoding? encoding = null, NamedPipeReaderOptions? options = null)
    {
        var pipeName = GeneratePipeName();
        var peer = CreatePeer(pipeName);
        var connect = NamedPipeFactories.DefaultClientFactory(pipeName);
        var connections = 0;
        using var reconnecting = CancellationTokenSource.CreateLinkedTokenSource(TestCancellationToken);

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
        }, TestCancellationToken);

        await using (peer) {
            await peer.WaitForConnectionAsync(TestCancellationToken);
            await peer.WriteAsync(bytes, TestCancellationToken);
        }

        await reading;
        return lines;
    }


    //Some tests write before they read. On Windows such a write never completes unless the pipe has a buffer to hold it.
    private static NamedPipeServerStream CreatePeer(string pipeName)
        => new(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096);


    private static ValueTask WriteAsync(PipeStream peer, string text)
        => peer.WriteAsync(Encoding.UTF8.GetBytes(text), TestCancellationToken);


    private static string Clef(string message)
        => $$"""{"@t":"2026-01-01T00:00:00Z","@mt":"{{message}}"}""" + "\n";


    //Throws on invalid bytes instead of replacing them
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    //Only guards which fail a hung test; no test depends on how long anything takes
    private const int HungTestTimeout = 30_000;
    private const int BlockedReadGuard = 10_000;
}
