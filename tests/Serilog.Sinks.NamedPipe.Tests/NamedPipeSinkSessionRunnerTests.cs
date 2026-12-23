using System.IO.Pipes;

using static Serilog.Sinks.NamedPipe.Tests.SinkTestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeSinkSessionRunnerTests
{
    [Fact(Timeout = GuardMilliseconds)]
    public async Task Runner_CanCallTheSessionAgainAfterAFailedConnection()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 1
            ? throw new IOException("No pipe")
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        Exception? firstFailure = null;
        PipeSessionRunner runner = async (session, cancellationToken) => {
            try {
                await session(cancellationToken);
            } catch (IOException ex) {
                firstFailure = ex;
                await session(cancellationToken);
            }
        };
        await using var sink = new NamedPipeSink(factory, null, null, 100, runner);

        sink.Emit(CreateEvent("delivered"));

        Assert.Equal("delivered", await pipes.ReadEventAsync());
        Assert.Equal("No pipe", firstFailure?.Message);
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Session_WhenThePipeBreaksBeforeAnyWrite_ShouldThrowAndCanBeCalledAgain()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = cancellationToken => ++calls == 1
            ? ConnectedPipes.DroppedByPeerAsync(cancellationToken)
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        Exception? firstFailure = null;
        PipeSessionRunner runner = async (session, cancellationToken) => {
            try {
                await session(cancellationToken);
            } catch (IOException ex) {
                firstFailure = ex;
                await session(cancellationToken);
            }
        };
        await using var sink = new NamedPipeSink(factory, null, null, 100, runner);

        sink.Emit(CreateEvent("delivered"));

        Assert.Equal("delivered", await pipes.ReadEventAsync());
        Assert.NotNull(firstFailure);
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Session_WhenThePipeBreaksAfterAWrite_ShouldReturnNormally()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var outcome = new TaskCompletionSource<Exception?>();
        //No drain time limit, because the last event stays queued
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, Recording(outcome), drainTimeout: TimeSpan.Zero);

        sink.Emit(CreateEvent("delivered"));
        Assert.Equal("delivered", await pipes.ReadEventAsync());
        pipes.Peer.Dispose();
        sink.Emit(CreateEvent("lost connection"));

        Assert.Null(await outcome.Task.WaitAsync(TestCancellationToken));
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Session_WhenTheSinkIsDisposed_ShouldEndWithOperationCanceled_WhicheverTokenItWasGiven()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var outcome = new TaskCompletionSource<Exception?>();
        var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, Recording(outcome, CancellationToken.None));

        sink.Emit(CreateEvent("delivered"));
        Assert.Equal("delivered", await pipes.ReadEventAsync());
        await sink.DisposeAsync();

        Assert.IsAssignableFrom<OperationCanceledException>(await outcome.Task.WaitAsync(TestCancellationToken));
    }


    [Fact(Timeout = GuardMilliseconds)]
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

        Assert.IsAssignableFrom<OperationCanceledException>(await outcome.Task.WaitAsync(TestCancellationToken));
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Session_WhenAnotherIsRunning_ShouldThrowInvalidOperation()
    {
        var overlapping = new TaskCompletionSource<Exception>();
        PipeStreamFactory factory = async cancellationToken => {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new IOException("Unreachable");
        };
        PipeSessionRunner runner = async (session, cancellationToken) => {
            var first = session(cancellationToken);
            try {
                await session(cancellationToken);
            } catch (Exception ex) {
                overlapping.TrySetResult(ex);
            }
            await first;
        };
        await using var sink = new NamedPipeSink(factory, null, null, 100, runner);

        Assert.IsType<InvalidOperationException>(await overlapping.Task.WaitAsync(TestCancellationToken));
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData("returns without calling the session")]
    [InlineData("throws")]
    [InlineData("is cancelled by something other than the sink")]
    public async Task Sink_WhenTheRunnerNeverRunsASession_ShouldKeepGoingWithBackoff(string behaviour)
    {
        var clock = new ControlledTimeProvider();
        PipeSessionRunner runner = (_, _) => behaviour switch {
            "throws" => throw new InvalidOperationException("Policy gave up"),
            "is cancelled by something other than the sink" => throw new OperationCanceledException(),
            _ => default
        };
        await using var sink = new NamedPipeSink(_ => throw new IOException("Unused"), null, null, 100, runner, clock);

        foreach (var milliseconds in new[] { 100, 200, 400 }) {
            var wait = await clock.NextWaitAsync();
            Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), wait.Duration);
            wait.Complete();
        }
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Dispose_DuringTheSinksOwnWait_ShouldComplete()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(_ => throw new IOException("No pipe"), null, null, 100, timeProvider: clock);
        await clock.NextWaitAsync();

        await sink.DisposeAsync();
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Dispose_WhileAWriteIsStalled_ShouldComplete()
    {
        using var pipes = await ConnectedPipes.CreateAsync();
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, 100, timeProvider: clock);

        //Far more than the pipe buffers, and the peer reads only enough to know that the write has started
        sink.Emit(CreateEvent(new string('x', 16 * 1024 * 1024)));
        Assert.Equal(1, await pipes.Peer.ReadAsync(new byte[1], TestCancellationToken));

        var disposing = sink.DisposeAsync();
        (await clock.NextWaitAsync()).Complete();

        await disposing;
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_ShouldRunSessionsThroughTheSuppliedRunner(string method)
    {
        var called = new TaskCompletionSource();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            called.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var name = $"SSNP-{Guid.NewGuid():N}";
        var configuration = new LoggerConfiguration();
        _ = method switch {
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient) => configuration.WriteTo.NamedPipeClient(name, sessionRunner: runner),
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer) => configuration.WriteTo.NamedPipeServer(name, sessionRunner: runner),
            _ => configuration.WriteTo.NamedPipe(_ => throw new IOException("Unused"), sessionRunner: runner)
        };
        await using var logger = configuration.CreateLogger();

        await called.Task.WaitAsync(TestCancellationToken);
    }


    private static PipeSessionRunner Recording(TaskCompletionSource<Exception?> outcome, CancellationToken? token = null)
        => async (session, cancellationToken) => {
            try {
                await session(token ?? cancellationToken);
                outcome.TrySetResult(null);
            } catch (Exception ex) {
                outcome.TrySetResult(ex);
            }
        };
}
