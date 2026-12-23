using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;

using Hypothesist;

using Serilog.Events;
using Serilog.Sinks.NamedPipe.Reader.Extensions;

using TUnit.Assertions.Enums;

using static Serilog.Sinks.NamedPipe.Tests.TestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

[NotInParallel(nameof(NamedPipeSinkTests))]
public class NamedPipeSinkTests
{
    public NamedPipeSinkTests()
    {
        //SelfLog is global: write to whichever test is running
        Debugging.SelfLog.Enable(message => TestContext.Current?.Output.WriteLine(message));
    }


    #region Writing

    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeServer_WhenEmitting_ShouldWriteToNamedPipeCorrectly()
    {
        //Setup the sink
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultServerFactory(pipeName);
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);

        //Setup the receiver
        await using var receiver = new NamedPipeClientStream(".", pipeName, PipeDirection.In, PipeOptions.Asynchronous);
        await receiver.ConnectAsync(TestCancellationToken);
        using var reader = new StreamReader(receiver);
        await Assert.That(receiver.IsConnected).IsTrue();

        sink.Emit(CreateEvent("Hello unit test"));

        await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Hello unit test");
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeClient_WhenEmitting_ShouldWriteToNamedPipeCorrectly()
    {
        //Setup the sink
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultClientFactory(pipeName);
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);

        //Setup the receiver
        await using var receiver = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await receiver.WaitForConnectionAsync(TestCancellationToken);
        using var reader = new StreamReader(receiver);
        await Assert.That(receiver.IsConnected).IsTrue();

        sink.Emit(CreateEvent("Hello unit test"));

        await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Hello unit test");
    }


#pragma warning disable CA1416
    [Test, Timeout(GuardMilliseconds)]
    [RunOn(OS.Windows)]
    public async Task NamedPipeServerWithCustomFactory_WhenEmittingMessages_ShouldWriteToNamedPipeCorrectly()
    {
        const string expectedMessageText = "Sink should write this log as a named-pipe Message rather than a stream of bytes";
        var pipeName = GeneratePipeName();

        //Custom factory which creates a named-pipe server stream and waits for a client to connect
        var pipeFactory = NamedPipeFactories.CreateFactory(
            //A named-pipe needs to be bi-directional (PipeDirection.InOut) to use Message transmision-mode
            () => new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous),
            (server, cancellationToken) => server.WaitForConnectionAsync(TestCancellationToken)
        );
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);

        //Create a client to connect to the sink's named-pipe server
        await using var receiver = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await receiver.ConnectAsync(TestCancellationToken);
        //ReadMode must be manually set to PipeTransmissionMode.Message after connecting to allow reading Messages on the client side of the pipe
        receiver.ReadMode = PipeTransmissionMode.Message;

        sink.Emit(CreateEvent(expectedMessageText));

        //ReadMessageStringAsync is an extension method defined in the PipeStreamExtensions class of this project and will read an entire message (string)
        var message = await receiver.ReadMessageStringAsync(cancellationToken: TestCancellationToken);
        var renderedMessageText = Render(message!);

        await Assert.That(renderedMessageText).IsEqualTo(expectedMessageText);
    }
#pragma warning restore CA1416


#pragma warning disable CA1416
    [Test, Timeout(GuardMilliseconds)]
    [RunOn(OS.Windows)]
    public async Task NamedPipeClientWithCustomFactory_WhenEmittingMessages_ShouldWriteToNamedPipeCorrectly()
    {
        const string expectedMessageText = "Sink should write this log as a named-pipe Message rather than a stream of bytes";
        var pipeName = GeneratePipeName();

        //Custom factory which creates a named-pipe server stream and waits for a client to connect
        var pipeFactory = NamedPipeFactories.CreateFactory(
            //A named-pipe needs to be bi-directional (PipeDirection.InOut) to use Message transmision-mode
            () => new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous),
            (client, cancellationToken) => client.ConnectAsync(TestCancellationToken)
        );
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);

        //Create a server for the sink's named-pipe client to connect to
        await using var receiver = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Message, PipeOptions.Asynchronous);
        await receiver.WaitForConnectionAsync(TestCancellationToken);

        sink.Emit(CreateEvent(expectedMessageText));

        //ReadMessageStringAsync is an extension method defined in the PipeStreamExtensions class of this project and will read an entire message (string)
        var message = await receiver.ReadMessageStringAsync(cancellationToken: TestCancellationToken);
        var renderedMessageText = Render(message!);

        await Assert.That(renderedMessageText).IsEqualTo(expectedMessageText);
    }
#pragma warning restore CA1416


    [Test, Timeout(GuardMilliseconds)]
    [Arguments(0)]
    [Arguments(100_000)]
    public async Task Emit_FromSeveralThreads_ShouldWriteEveryEventOnce(int capacity)
    {
        const int threads = 8;
        const int eventsPerThread = 500;
        using var pipes = await ConnectedPipes.CreateAsync();
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, capacity);
        var expected = Enumerable.Range(0, threads * eventsPerThread).Select(x => x.ToString()).ToList();

        using var start = new Barrier(threads);
        var emitters = Enumerable.Range(0, threads).Select(thread => new Thread(() => {
            if (!start.SignalAndWait(GuardMilliseconds)) {
                return;
            }
            for (var i = 0; i < eventsPerThread; i++) {
                sink.Emit(CreateEvent(expected[thread * eventsPerThread + i]));
            }
        }) { IsBackground = true }).ToList();
        emitters.ForEach(x => x.Start());

        var received = new List<string>();
        while (received.Count < expected.Count) {
            received.Add(await pipes.ReadEventAsync());
        }
        foreach (var emitter in emitters) {
            await Assert.That(emitter.Join(GuardMilliseconds)).IsTrue();
        }

        await Assert.That(received.Order()).IsEquivalentTo(expected.Order(), CollectionOrdering.Matching);
    }

    #endregion


    #region Queueing

    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeServer_WhenEmittingWhileDisconnected_ShouldQueueLogEventsUpToCapacity()
    {
        //Setup the sink
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultServerFactory(pipeName);
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 10);

        var queued = 0;
        var dropped = 0;
        sink.OnQueueSuccess += (_, _) => queued++;
        sink.OnQueueFailure += (_, _) => dropped++;

        //Emit 20 log events while the pipe is disconnected
        for (var i = 0; i < 20; i++) {
            sink.Emit(CreateEvent(i.ToString()));
        }

        //We had set capacity to 10, so only the first 10 log events should be queued up; the rest should have been dropped
        await Assert.That(sink.LogChannel.Reader.Count).IsEqualTo(10);
        await Assert.That(queued).IsEqualTo(10);
        await Assert.That(dropped).IsEqualTo(10);

        //Subscribe for notifications of successful log writes and inform the hypothesis of remaining queue size
        var observer = new Observer<int>();
        var hypothesis = Hypothesis.On(observer).Timebox(DefaultTimeout);
        
        sink.OnWriteSuccess += (source, _) => observer.Add(source.LogChannel.Reader.Count);

        //Allow all of those 10 queued log events to be delivered
        await using var receiver = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await receiver.ConnectAsync(TestCancellationToken);
        using var reader = new StreamReader(receiver);
        for (var i = 0; i < 10; i++) {
            await Assert.That(await ReadEventAsync(reader)).IsEqualTo(i.ToString());
        }

        //Validate the hypothesis that there are no more log events queued up
        await hypothesis.Any().Match(queueSize => queueSize == 0).Validate(TestCancellationToken);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeClient_WhenEmittingWhileDisconnected_ShouldQueueLogEventsUpToCapacity()
    {
        //Setup the sink
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultClientFactory(pipeName);
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 10);

        var queued = 0;
        var dropped = 0;
        sink.OnQueueSuccess += (_, _) => queued++;
        sink.OnQueueFailure += (_, _) => dropped++;

        //Emit 20 log events while the pipe is disconnected
        for (var i = 0; i < 20; i++) {
            sink.Emit(CreateEvent(i.ToString()));
        }

        //We had set capacity to 10, so only the first 10 log events should be queued up; the rest should have been dropped
        await Assert.That(sink.LogChannel.Reader.Count).IsEqualTo(10);
        await Assert.That(queued).IsEqualTo(10);
        await Assert.That(dropped).IsEqualTo(10);

        //Subscribe for notifications of successful log writes and inform the hypothesis of remaining queue size
        var observer = new Observer<int>();
        var hypothesis = Hypothesis.On(observer).Timebox(DefaultTimeout);
        sink.OnWriteSuccess += (source, _) => observer.Add(source.LogChannel.Reader.Count);

        //Allow all of those 10 queued log events to be delivered
        await using var receiver = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await receiver.WaitForConnectionAsync(TestCancellationToken);
        using var reader = new StreamReader(receiver);
        for (var i = 0; i < 10; i++) {
            await Assert.That(await ReadEventAsync(reader)).IsEqualTo(i.ToString());
        }

        //Validate the hypothesis that there are no more log events queued up
        await hypothesis.Any().Match(queueSize => queueSize == 0).Validate(TestCancellationToken);
    }

    #endregion


    #region Reconnecting

    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeClient_WhenNamedPipeIsBroken_ShouldReconnect()
    {
        using var pipeBrokenSemaphore = new SemaphoreSlim(0, 1);

        //Setup the sink
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultClientFactory(pipeName);
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);
        sink.OnPipeBroken += (sender, args) => { pipeBrokenSemaphore.Release(); };

        //Create an initial connection to read from the pipe, then break the pipe by allowing the connection to be disposed
        await using (var receiver = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous)) {
            await receiver.WaitForConnectionAsync(TestCancellationToken);
            using var reader = new StreamReader(receiver);

            sink.Emit(CreateEvent("Message while connected"));

            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Message while connected");
        }


        //Logging while the pipe is broken allows the sink to detect and start reconnecting
        sink.Emit(CreateEvent("Detect broken pipe"));

        //Wait for the broken pipe to be detected before proceeding with trying to re-establish the connection
        await Assert.That(await pipeBrokenSemaphore.WaitAsync(DefaultTimeout, TestCancellationToken)).IsTrue();


        //Create a second connection to read from the pipe
        await using (var receiver = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous)) {
            await receiver.WaitForConnectionAsync(TestCancellationToken);
            using var reader = new StreamReader(receiver);

            //Logs (such as the following) which were queued while the pipe was not connected, are finally delivered here upon reconnection
            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Detect broken pipe");

            sink.Emit(CreateEvent("Another message while connected"));

            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Another message while connected");
        }
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task NamedPipeServer_WhenNamedPipeIsBroken_ShouldReconnect()
    {
        using var listeningSemaphore = new SemaphoreSlim(0);

        //Setup the sink, signalling each time it has a new server pipe waiting for a client
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.CreateFactory(
            () => new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous),
            (server, cancellationToken) => {
                var connection = server.WaitForConnectionAsync(cancellationToken);
                listeningSemaphore.Release();
                return connection;
            }
        );
        await using var sink = new NamedPipeSink(pipeFactory, null, null, 100);
        await Assert.That(await listeningSemaphore.WaitAsync(DefaultTimeout, TestCancellationToken)).IsTrue();

        //Create an initial connection to read from the pipe, then break the pipe by allowing the connection to be disposed
        await using (var receiver = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous)) {
            await receiver.ConnectAsync(TestCancellationToken);
            using var reader = new StreamReader(receiver);

            sink.Emit(CreateEvent("Message while connected"));

            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Message while connected");
        }


        //Logging while the pipe is broken allows the sink to detect and start reconnecting
        sink.Emit(CreateEvent("Detect broken pipe"));

        //The sink disposes the broken pipe before making the next one, so connecting any earlier could reach the broken one
        await Assert.That(await listeningSemaphore.WaitAsync(DefaultTimeout, TestCancellationToken)).IsTrue();


        //Create a second connection to read from the pipe
        await using (var receiver = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous)) {
            await receiver.ConnectAsync(TestCancellationToken);
            using var reader = new StreamReader(receiver);

            //Logs (such as the following) which were queued while the pipe was not connected, are finally delivered here upon reconnection
            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Detect broken pipe");

            sink.Emit(CreateEvent("Another message while connected"));

            await Assert.That(await ReadEventAsync(reader)).IsEqualTo("Another message while connected");
        }
    }

    #endregion


    #region Retrying

    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenTheFactoryAlwaysFails_ShouldWaitLongerEachTimeUpToThirtySeconds()
    {
        var clock = new ControlledTimeProvider();
        await using var sink = new NamedPipeSink(FailingFactory, null, null, 100, timeProvider: clock);

        await CompleteWaitsAsync(clock, 100, 200, 400, 800, 1600, 3200, 6400, 12800, 25600, 30000, 30000);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenTheFactoryThrowsOperationCanceled_ShouldRetry()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 1
            ? throw new OperationCanceledException("Connect timed out")
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        //No drain time limit, so that a failed assertion does not leave disposal waiting for this clock
        await using var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);

        sink.Emit(CreateEvent("after timeout"));
        (await clock.NextWaitAsync()).Complete();

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("after timeout");
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenThePeerDropsConnectionsBeforeAnyWrite_ShouldKeepWaitingLonger()
    {
        var clock = new ControlledTimeProvider();
        //No drain time limit, because the event stays queued and this clock only advances when told to
        await using var sink = new NamedPipeSink(ConnectedPipes.DroppedByPeerAsync, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);
        sink.Emit(CreateEvent("never delivered"));

        await CompleteWaitsAsync(clock, 100, 200, 400);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAnEventIsWritten_ShouldResetTheWait()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 3
            ? new ValueTask<PipeStream>(pipes.SinkEnd)
            : throw new IOException("No pipe");
        //No drain time limit, because an event stays queued and this clock only advances when told to
        await using var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);

        await CompleteWaitsAsync(clock, 100, 200);
        sink.Emit(CreateEvent("delivered"));
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");

        //Break the pipe: the next write fails, and the run after it cannot connect
        pipes.Peer.Dispose();
        sink.Emit(CreateEvent("lost connection"));

        await Assert.That((await clock.NextWaitAsync()).Duration).IsEqualTo(TimeSpan.FromMilliseconds(100));
        await Assert.That(calls).IsEqualTo(4);
    }


    /// <summary>Checks how long each of the next waits is, then ends it.</summary>
    private static async Task CompleteWaitsAsync(ControlledTimeProvider clock, params int[] milliseconds)
    {
        foreach (var expected in milliseconds) {
            var wait = await clock.NextWaitAsync();
            await Assert.That(wait.Duration).IsEqualTo(TimeSpan.FromMilliseconds(expected));
            wait.Complete();
        }
    }


    private static ValueTask<PipeStream> FailingFactory(CancellationToken cancellationToken)
        => throw new IOException("No pipe");

    #endregion


    #region Formatting

    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAnEventCannotBeFormatted_ShouldDropAndReportItAndWriteTheNextToTheSamePipe()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => {
            calls++;
            return new ValueTask<PipeStream>(pipes.SinkEnd);
        };
        //No drain time limit, so that a failed assertion does not leave disposal waiting for this clock
        await using var sink = new NamedPipeSink(factory, null, new FlushingFormatter(), 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);
        var failures = new List<(string Message, Exception Exception)>();
        sink.OnWriteFailure += (_, logEvent, ex) => failures.Add((logEvent.MessageTemplate.Text, ex));

        sink.Emit(CreateEvent("before"));
        sink.Emit(CreateEvent("unformattable"));
        sink.Emit(CreateEvent("after"));

        //Each raw line must be a whole event, with none of the failed event's partial text
        await Assert.That(Render(await pipes.ReadLineAsync())).IsEqualTo("before");
        var next = await pipes.ReadLineAsync();
        await Assert.That(next).DoesNotContain("partial");
        await Assert.That(Render(next)).IsEqualTo("after");
        var failure = await Assert.That(failures).HasSingleItem();
        await Assert.That(failure.Message).IsEqualTo("unformattable");
        await Assert.That(failure.Exception).IsTypeOf<FormatException>();
        await Assert.That(calls).IsEqualTo(1);
    }



    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAnEventCannotBeEncoded_ShouldDropAndReportItAndWriteTheNextToTheSamePipe()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => {
            calls++;
            return new ValueTask<PipeStream>(pipes.SinkEnd);
        };
        //This encoding throws on a lone surrogate instead of replacing it
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        //No drain time limit, so that a failed assertion does not leave disposal waiting for this clock
        await using var sink = new NamedPipeSink(factory, encoding, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);
        var failures = new List<(string Message, Exception Exception)>();
        sink.OnWriteFailure += (_, logEvent, ex) => failures.Add((logEvent.MessageTemplate.Text, ex));

        sink.Emit(CreateEvent("before"));
        sink.Emit(CreateEvent("lone \ud800 surrogate"));
        sink.Emit(CreateEvent("after"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("before");
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("after");
        var failure = await Assert.That(failures).HasSingleItem();
        await Assert.That(failure.Message).IsEqualTo("lone \ud800 surrogate");
        await Assert.That(failure.Exception).IsTypeOf<EncoderFallbackException>();
        await Assert.That(calls).IsEqualTo(1);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenTheFormatterFlushesAndThePipeIsBroken_ShouldWriteTheEventToTheNextPipe()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = cancellationToken => ++calls == 1
            ? ConnectedPipes.DroppedByPeerAsync(cancellationToken)
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        //No drain time limit, so that a failed assertion does not leave disposal waiting
        await using var sink = new NamedPipeSink(factory, null, new FlushingFormatter(), 100, RetryingOnce(), drainTimeout: TimeSpan.Zero);

        sink.Emit(CreateEvent("delivered"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
    }

    #endregion


    #region Session runner

    [Test, Timeout(GuardMilliseconds)]
    public async Task Runner_CanCallTheSessionAgainAfterAFailedConnection()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 1
            ? throw new IOException("No pipe")
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        Exception? firstFailure = null;
        await using var sink = new NamedPipeSink(factory, null, null, 100, RetryingOnce(ex => firstFailure = ex));

        sink.Emit(CreateEvent("delivered"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
        await Assert.That(firstFailure?.Message).IsEqualTo("No pipe");
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Session_WhenThePipeBreaksBeforeAnyWrite_ShouldThrowAndCanBeCalledAgain()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = cancellationToken => ++calls == 1
            ? ConnectedPipes.DroppedByPeerAsync(cancellationToken)
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        Exception? firstFailure = null;
        await using var sink = new NamedPipeSink(factory, null, null, 100, RetryingOnce(ex => firstFailure = ex));

        sink.Emit(CreateEvent("delivered"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
        await Assert.That(firstFailure).IsNotNull();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Session_WhenThePipeBreaksAfterAWrite_ShouldReturnNormally()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var outcome = new TaskCompletionSource<Exception?>();
        //No drain time limit, because the last event stays queued
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, Recording(outcome), drainTimeout: TimeSpan.Zero);

        sink.Emit(CreateEvent("delivered"));
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
        pipes.Peer.Dispose();
        sink.Emit(CreateEvent("lost connection"));

        await Assert.That(await outcome.Task.WaitAsync(TestCancellationToken)).IsNull();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Session_WhenTheSinkIsDisposed_ShouldEndWithOperationCanceled_WhicheverTokenItWasGiven()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var outcome = new TaskCompletionSource<Exception?>();
        var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, Recording(outcome, CancellationToken.None));

        sink.Emit(CreateEvent("delivered"));
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
        await sink.DisposeAsync();

        await Assert.That(await outcome.Task.WaitAsync(TestCancellationToken)).IsAssignableTo<OperationCanceledException>();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Session_WhenDisposingMakesTheFactoryFail_ShouldEndWithOperationCanceled()
    {
        var connecting = new TaskCompletionSource();
        PipeStreamFactory factory = async cancellationToken => {
            connecting.TrySetResult();
            try {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            } catch (OperationCanceledException) {
                //Some pipe APIs report an aborted connection this way
            }
            throw new IOException("Aborted");
        };
        var outcome = new TaskCompletionSource<Exception?>();
        var sink = new NamedPipeSink(factory, null, null, 100, Recording(outcome));

        await connecting.Task.WaitAsync(TestCancellationToken);
        await sink.DisposeAsync();

        await Assert.That(await outcome.Task.WaitAsync(TestCancellationToken)).IsAssignableTo<OperationCanceledException>();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Session_WhenAnotherIsRunning_ShouldThrowInvalidOperation()
    {
        var overlapping = new TaskCompletionSource<Exception>();
        PipeSessionRunner runner = async (session, cancellationToken) => {
            var first = session(cancellationToken);
            try {
                await session(cancellationToken);
            } catch (Exception ex) {
                overlapping.TrySetResult(ex);
            }
            await first;
        };
        await using var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100, runner);

        await Assert.That(await overlapping.Task.WaitAsync(TestCancellationToken)).IsTypeOf<InvalidOperationException>();
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments("returns without calling the session")]
    [Arguments("throws")]
    [Arguments("is cancelled by something other than the sink")]
    public async Task Sink_WhenTheRunnerNeverRunsASession_ShouldKeepGoingWithBackoff(string behaviour)
    {
        var clock = new ControlledTimeProvider();
        PipeSessionRunner runner = (_, _) => behaviour switch {
            "throws" => throw new InvalidOperationException("Policy gave up"),
            "is cancelled by something other than the sink" => throw new OperationCanceledException(),
            _ => default
        };
        await using var sink = new NamedPipeSink(_ => throw new IOException("Unused"), null, null, 100, runner, clock);

        await CompleteWaitsAsync(clock, 100, 200, 400);
    }


    /// <summary>A runner which runs the session again if it fails with an <see cref="IOException"/>.</summary>
    private static PipeSessionRunner RetryingOnce(Action<IOException>? onFailure = null)
        => async (session, cancellationToken) => {
            try {
                await session(cancellationToken);
            } catch (IOException ex) {
                onFailure?.Invoke(ex);
                await session(cancellationToken);
            }
        };


    private static PipeSessionRunner Recording(TaskCompletionSource<Exception?> outcome, CancellationToken? token = null)
        => async (session, cancellationToken) => {
            try {
                await session(token ?? cancellationToken);
                outcome.TrySetResult(null);
            } catch (Exception ex) {
                outcome.TrySetResult(ex);
            }
        };

    #endregion


    #region Event handlers

    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAWriteSuccessHandlerThrows_ShouldKeepThePipeAndReportNoFailure()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var failures = 0;
        var broken = 0;
        //No drain time limit, so that a failed assertion does not leave disposal waiting
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, drainTimeout: TimeSpan.Zero);
        sink.OnWriteSuccess += (_, _) => throw new InvalidOperationException("Handler failed");
        sink.OnWriteFailure += (_, _, _) => failures++;
        sink.OnPipeBroken += (_, _) => broken++;

        sink.Emit(CreateEvent("first"));
        sink.Emit(CreateEvent("second"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("first");
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("second");
        await Assert.That(failures).IsEqualTo(0);
        await Assert.That(broken).IsEqualTo(0);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAMessagePumpErrorHandlerThrows_ShouldLogItAndKeepSending()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        //The pump starts in the constructor, so the first connection must not fail until the handler is in place
        var subscribed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PipeStreamFactory factory = async cancellationToken => {
            if (++calls == 1) {
                await subscribed.Task.WaitAsync(cancellationToken);
                throw new IOException("No pipe");
            }
            return pipes.SinkEnd;
        };
        var logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CompleteWhenLogged(logged, "pump error handler failed");
        await using var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);
        sink.OnMessagePumpError += (_, _) => throw new InvalidOperationException("The pump error handler failed");
        subscribed.SetResult();

        sink.Emit(CreateEvent("delivered"));
        await logged.Task.WaitAsync(TestCancellationToken);
        (await clock.NextWaitAsync()).Complete();

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAWriteFailureHandlerThrows_ShouldKeepThePipe()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var broken = 0;
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, new FlushingFormatter(), 100, drainTimeout: TimeSpan.Zero);
        sink.OnWriteFailure += (_, _, _) => throw new InvalidOperationException("Handler failed");
        sink.OnPipeBroken += (_, _) => broken++;

        sink.Emit(CreateEvent("unformattable"));
        sink.Emit(CreateEvent("after"));

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("after");
        await Assert.That(broken).IsEqualTo(0);
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task WhenAMessagePumpStoppedHandlerThrows_ShouldLogIt()
    {
        var logged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        CompleteWhenLogged(logged, "stopped handler failed");
        var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100);
        sink.OnMessagePumpStopped += _ => throw new InvalidOperationException("The stopped handler failed");

        await sink.DisposeAsync();

        await logged.Task.WaitAsync(TestCancellationToken);
    }


    //Keeps writing to the test's output, as the handler which the constructor sets does
    private static void CompleteWhenLogged(TaskCompletionSource logged, string text)
        => Debugging.SelfLog.Enable(message => {
            TestContext.Current?.Output.WriteLine(message);
            if (message.Contains(text)) {
                logged.TrySetResult();
            }
        });


    [Test, Timeout(GuardMilliseconds)]
    [Arguments(nameof(NamedPipeSink.OnPipeBroken))]
    [Arguments(nameof(NamedPipeSink.OnPipeDisconnected))]
    public async Task WhenAPipeHandlerThrowsAfterAWrite_ShouldStillEndTheSessionNormally(string handler)
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var outcome = new TaskCompletionSource<Exception?>();
        //No drain time limit, because the last event stays queued
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, Recording(outcome), drainTimeout: TimeSpan.Zero);
        NamedPipeSinkEventHandler<PipeStream> throwing = (_, _) => throw new InvalidOperationException("Handler failed");
        if (handler == nameof(NamedPipeSink.OnPipeBroken)) {
            sink.OnPipeBroken += throwing;
        } else {
            sink.OnPipeDisconnected += throwing;
        }

        sink.Emit(CreateEvent("delivered"));
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("delivered");
        pipes.Peer.Dispose();
        sink.Emit(CreateEvent("lost connection"));

        await Assert.That(await outcome.Task.WaitAsync(TestCancellationToken)).IsNull();
    }

    #endregion


    #region Disposing

    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_ShouldCancelPumpAndCompleteReader()
    {
        Task worker;
        ChannelReader<LogEvent> reader;

        using var stoppedSemaphore = new SemaphoreSlim(0, 1);

        //Setup the sink and then dispose of it
        var pipeName = GeneratePipeName();
        var pipeFactory = NamedPipeFactories.DefaultServerFactory(pipeName);
        await using (var sink = new NamedPipeSink(pipeFactory, null, null, 100)) {
            sink.OnMessagePumpStopped += _ => { stoppedSemaphore.Release(); };

            worker = sink.Worker;
            reader = sink.LogChannel.Reader;

            #if !NET6_0_OR_GREATER
            //NOTE: Shouldn't need the following NamedPipeClientStream code below, but it's the only way to reliably run
            //this unit-test and avoid an old .NET bug (https://github.com/dotnet/runtime/issues/40289) which can cause
            //the server to hang forever on Unix systems. Microsoft fixed it in .NET 6.0, however we still need to support
            //and test older versions of .NET.
            await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(TestCancellationToken);
            #endif
        }

        //Wait until the message pump has stopped
        await Assert.That(await stoppedSemaphore.WaitAsync(DefaultTimeout, TestCancellationToken)).IsTrue();

        //The reader and worker tasks should now be completed
        await Assert.That(worker.IsCompleted).IsTrue().Because("Worker task should be completed");
        await Assert.That(reader.Completion.IsCompleted).IsTrue().Because("Channel Reader should be completed");
    }


    //The sink is not disposed by the test itself, so that a disposal which blocks the pump fails the test rather than hanging it
    [Test, Timeout(GuardMilliseconds)]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Dispose_FromAnEventHandler_ShouldNotWaitAndShouldStillWriteTheQueuedEvents(bool asynchronously)
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var connection = new TaskCompletionSource<PipeStream>(TaskCreationOptions.RunContinuationsAsynchronously);
        var returned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(connection.Task), null, null, 100, timeProvider: clock);
        sink.OnPipeConnected += (_, _) => {
            if (asynchronously) {
                sink.DisposeAsync().AsTask().GetAwaiter().GetResult();
            } else {
                sink.Dispose();
            }
            returned.SetResult();
        };

        sink.Emit(CreateEvent("first"));
        sink.Emit(CreateEvent("second"));
        connection.SetResult(pipes.SinkEnd);

        await returned.Task.WaitAsync(TestCancellationToken);
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("first");
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("second");
        //The pump stops by itself, which ends its task as cancelled
        await Task.WhenAny(sink.Worker).WaitAsync(TestCancellationToken);
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Dispose_WithQueuedEvents_ShouldWriteThemOnceTheReaderConnects(bool asynchronously)
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var connect = new TaskCompletionSource();
        var calls = 0;
        PipeStreamFactory factory = async cancellationToken => {
            calls++;
            await connect.Task.WaitAsync(cancellationToken);
            return pipes.SinkEnd;
        };
        var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock);
        var errors = new List<Exception>();
        sink.OnMessagePumpError += (_, ex) => errors.Add(ex);

        sink.Emit(CreateEvent("first"));
        sink.Emit(CreateEvent("second"));
        var disposing = asynchronously
            ? sink.DisposeAsync().AsTask()
            : Task.Run(sink.Dispose, TestCancellationToken);

        //Disposing has started once it asks the clock for its time limit
        await Assert.That((await clock.NextWaitAsync()).Duration).IsEqualTo(TimeSpan.FromSeconds(2));
        connect.SetResult();

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("first");
        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("second");
        await disposing;
        await Task.WhenAny(sink.Worker);
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(errors).IsEmpty();
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Dispose_WithNoReader_ShouldCompleteWhenTheTimeLimitPasses(bool asynchronously)
    {
        var clock = new ControlledTimeProvider();
        var name = GeneratePipeName();
        var sink = new NamedPipeSink(NamedPipeFactories.DefaultServerFactory(name), null, null, 100, timeProvider: clock);

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = asynchronously
            ? sink.DisposeAsync().AsTask()
            : Task.Run(sink.Dispose, TestCancellationToken);
        var limit = await clock.NextWaitAsync();
        await Assert.That(disposing.IsCompleted).IsFalse();
        limit.Complete();

        await disposing;
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_DuringTheSinksOwnWait_ShouldEndTheWaitAndTryAgain()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 1
            ? throw new IOException("No pipe")
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock);
        //The backoff wait, which the test never completes
        await clock.NextWaitAsync();

        sink.Emit(CreateEvent("queued"));
        var disposing = sink.DisposeAsync();

        await Assert.That(await pipes.ReadEventAsync()).IsEqualTo("queued");
        await disposing;
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_WhenEveryAttemptFails_ShouldSkipOnlyOneOfTheSinksWaits()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(FailingFactory, null, null, 100, timeProvider: clock);
        await clock.NextWaitAsync();

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = sink.DisposeAsync();

        //The time limit, the wait which disposing ends, then the wait after the one extra attempt
        var limit = await clock.NextWaitAsync();
        await Assert.That(limit.Duration).IsEqualTo(TimeSpan.FromSeconds(2));
        await Assert.That((await clock.NextWaitAsync()).Duration).IsEqualTo(TimeSpan.FromMilliseconds(200));
        limit.Complete();
        await disposing;
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_WithAnEmptyQueue_ShouldCompleteWithoutTheClockAdvancing()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100, timeProvider: clock);

        await sink.DisposeAsync();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_WithACustomTimeLimit_ShouldWaitThatLong()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.FromSeconds(7));

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = sink.DisposeAsync();
        var limit = await clock.NextWaitAsync();

        await Assert.That(limit.Duration).IsEqualTo(TimeSpan.FromSeconds(7));
        limit.Complete();
        await disposing;
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments("factory")]
    [Arguments("session runner")]
    public async Task Dispose_WhenEndingTheSinksWaitLeadsToABlockingCall_ShouldCompleteWhenTheTimeLimitPasses(string blocking)
    {
        var clock = new ControlledTimeProvider();
        var release = new ManualResetEventSlim();
        var calls = 0;

        //The first attempt fails, so that the sink waits. The next one blocks its thread
        void FailThenBlock()
        {
            if (Interlocked.Increment(ref calls) > 1) {
                release.Wait(2 * GuardMilliseconds);
            }
            throw new IOException("No pipe");
        }

        PipeSessionRunner? runner = blocking == "session runner"
            ? (_, _) => { FailThenBlock(); return default; }
            : null;
        var sink = new NamedPipeSink(_ => { FailThenBlock(); return default; }, null, null, 100, runner, clock);
        try {
            await clock.NextWaitAsync();
            sink.Emit(CreateEvent("undeliverable"));

            var disposing = Task.Run(sink.Dispose, TestCancellationToken);
            (await clock.NextWaitAsync()).Complete();

            await disposing.WaitAsync(TestCancellationToken);
        } finally {
            release.Set();
        }
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_WhenACancellationCallbackBlocks_ShouldCompleteWhenTheTimeLimitPasses()
    {
        var clock = new ControlledTimeProvider();
        var release = new ManualResetEventSlim();
        var connecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        PipeStreamFactory factory = async cancellationToken => {
            cancellationToken.Register(() => release.Wait(2 * GuardMilliseconds));
            connecting.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new IOException("Unreachable");
        };
        var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock);
        try {
            await connecting.Task.WaitAsync(TestCancellationToken);
            sink.Emit(CreateEvent("undeliverable"));

            var disposing = Task.Run(sink.Dispose, TestCancellationToken);
            (await clock.NextWaitAsync()).Complete();

            await disposing.WaitAsync(TestCancellationToken);
        } finally {
            release.Set();
        }
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments("factory")]
    [Arguments("session runner")]
    public async Task DisposeAsync_WhenItsTokenIsIgnored_ShouldStillComplete(string ignoring)
    {
        var clock = new ControlledTimeProvider();
        var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<PipeStream>();
        PipeStreamFactory factory = _ => {
            called.TrySetResult();
            return new ValueTask<PipeStream>(never.Task);
        };
        PipeSessionRunner? runner = ignoring == "session runner"
            ? (_, _) => {
                called.TrySetResult();
                return new ValueTask(never.Task);
            }
            : null;
        var sink = new NamedPipeSink(factory, null, null, 100, runner, clock);
        await called.Task.WaitAsync(TestCancellationToken);
        sink.Emit(CreateEvent("undeliverable"));

        var disposing = sink.DisposeAsync().AsTask();
        //The time limit for sending what is queued, then the one for the message pump to stop
        (await clock.NextWaitAsync()).Complete();
        var stopLimit = await clock.NextWaitAsync();
        await Assert.That(disposing.IsCompleted).IsFalse();
        stopLimit.Complete();

        await disposing.WaitAsync(TestCancellationToken);
    }


    [Test]
    public void Sink_WithANegativeTimeLimit_ShouldBeRejected()
    {
        //This includes Timeout.InfiniteTimeSpan, which would let disposing hang
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(
            () => new NamedPipeSink(WaitForeverAsync, null, null, 100, drainTimeout: Timeout.InfiniteTimeSpan));
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_DuringTheSinksOwnWait_ShouldComplete()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(FailingFactory, null, null, 100, timeProvider: clock);
        await clock.NextWaitAsync();

        await sink.DisposeAsync();
    }


    [Test, Timeout(GuardMilliseconds)]
    public async Task Dispose_WhileAWriteIsStalled_ShouldComplete()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, timeProvider: clock);

        //Far more than the pipe buffers, and the peer reads only enough to know that the write has started
        sink.Emit(CreateEvent(new string('x', 16 * 1024 * 1024)));
        await Assert.That(await pipes.Peer.ReadAsync(new byte[1], TestCancellationToken)).IsEqualTo(1);

        var disposing = sink.DisposeAsync();
        (await clock.NextWaitAsync()).Complete();

        await disposing;
    }

    #endregion


    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
}
