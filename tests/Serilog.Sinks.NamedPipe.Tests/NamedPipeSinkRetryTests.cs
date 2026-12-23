using System.IO.Pipes;

using static Serilog.Sinks.NamedPipe.Tests.SinkTestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeSinkRetryTests
{
    [Fact(Timeout = GuardMilliseconds)]
    public async Task WhenTheFactoryAlwaysFails_ShouldWaitLongerEachTimeUpToThirtySeconds()
    {
        var clock = new ControlledTimeProvider();
        await using var sink = new NamedPipeSink(FailingFactory, null, null, 100, timeProvider: clock);

        foreach (var milliseconds in new[] { 100, 200, 400, 800, 1600, 3200, 6400, 12800, 25600, 30000, 30000 }) {
            var wait = await clock.NextWaitAsync();
            Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), wait.Duration);
            wait.Complete();
        }
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task WhenTheFactoryThrowsOperationCanceled_ShouldRetry()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => ++calls == 1
            ? throw new OperationCanceledException("Connect timed out")
            : new ValueTask<PipeStream>(pipes.SinkEnd);
        await using var sink = new NamedPipeSink(factory, null, null, 100, timeProvider: clock);

        sink.Emit(CreateEvent("after timeout"));
        (await clock.NextWaitAsync()).Complete();

        Assert.Equal("after timeout", await pipes.ReadEventAsync());
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task WhenThePeerDropsConnectionsBeforeAnyWrite_ShouldKeepWaitingLonger()
    {
        var clock = new ControlledTimeProvider();
        //No drain time limit, because the event stays queued and this clock only advances when told to
        await using var sink = new NamedPipeSink(ConnectedPipes.DroppedByPeerAsync, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.Zero);
        sink.Emit(CreateEvent("never delivered"));

        foreach (var milliseconds in new[] { 100, 200, 400 }) {
            var wait = await clock.NextWaitAsync();
            Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), wait.Duration);
            wait.Complete();
        }
    }


    [Fact(Timeout = GuardMilliseconds)]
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

        foreach (var milliseconds in new[] { 100, 200 }) {
            var wait = await clock.NextWaitAsync();
            Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), wait.Duration);
            wait.Complete();
        }
        sink.Emit(CreateEvent("delivered"));
        Assert.Equal("delivered", await pipes.ReadEventAsync());

        //Break the pipe: the next write fails, and the run after it cannot connect
        pipes.Peer.Dispose();
        sink.Emit(CreateEvent("lost connection"));

        Assert.Equal(TimeSpan.FromMilliseconds(100), (await clock.NextWaitAsync()).Duration);
        Assert.Equal(4, calls);
    }


    private static ValueTask<PipeStream> FailingFactory(CancellationToken cancellationToken)
        => throw new IOException("No pipe");
}
