using System.IO.Pipes;

using static Serilog.Sinks.NamedPipe.Tests.SinkTestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeSinkDisposeTests
{
    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(false)]
    [InlineData(true)]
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
        Assert.Equal(TimeSpan.FromSeconds(2), (await clock.NextWaitAsync()).Duration);
        connect.SetResult();

        Assert.Equal("first", await pipes.ReadEventAsync());
        Assert.Equal("second", await pipes.ReadEventAsync());
        await disposing;
        await Task.WhenAny(sink.Worker);
        Assert.Equal(1, calls);
        Assert.Empty(errors);
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_WithNoReader_ShouldCompleteWhenTheTimeLimitPasses(bool asynchronously)
    {
        var clock = new ControlledTimeProvider();
        var name = $"SSNP-{Guid.NewGuid():N}";
        var sink = new NamedPipeSink(NamedPipeFactories.DefaultServerFactory(name), null, null, 100, timeProvider: clock);

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = asynchronously
            ? sink.DisposeAsync().AsTask()
            : Task.Run(sink.Dispose, TestCancellationToken);
        var limit = await clock.NextWaitAsync();
        Assert.False(disposing.IsCompleted);
        limit.Complete();

        await disposing;
    }


    [Fact(Timeout = GuardMilliseconds)]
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

        Assert.Equal("queued", await pipes.ReadEventAsync());
        await disposing;
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Dispose_WhenEveryAttemptFails_ShouldSkipOnlyOneOfTheSinksWaits()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(_ => throw new IOException("No pipe"), null, null, 100, timeProvider: clock);
        await clock.NextWaitAsync();

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = sink.DisposeAsync();

        //The time limit, the wait which disposing ends, then the wait after the one extra attempt
        var limit = await clock.NextWaitAsync();
        Assert.Equal(TimeSpan.FromSeconds(2), limit.Duration);
        Assert.Equal(TimeSpan.FromMilliseconds(200), (await clock.NextWaitAsync()).Duration);
        limit.Complete();
        await disposing;
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Dispose_WithAnEmptyQueue_ShouldCompleteWithoutTheClockAdvancing()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100, timeProvider: clock);

        await sink.DisposeAsync();
    }


    [Fact(Timeout = GuardMilliseconds)]
    public async Task Dispose_WithACustomTimeLimit_ShouldWaitThatLong()
    {
        var clock = new ControlledTimeProvider();
        var sink = new NamedPipeSink(WaitForeverAsync, null, null, 100, timeProvider: clock, drainTimeout: TimeSpan.FromSeconds(7));

        sink.Emit(CreateEvent("undeliverable"));
        var disposing = sink.DisposeAsync();
        var limit = await clock.NextWaitAsync();

        Assert.Equal(TimeSpan.FromSeconds(7), limit.Duration);
        limit.Complete();
        await disposing;
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_WithAZeroTimeLimit_ShouldCancelAsSoonAsTheLoggerIsDisposed(string method)
    {
        var sessionToken = new TaskCompletionSource<CancellationToken>();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            sessionToken.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var name = $"SSNP-{Guid.NewGuid():N}";
        var configuration = new LoggerConfiguration();
        _ = method switch {
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient) => configuration.WriteTo.NamedPipeClient(name, sessionRunner: runner, drainTimeout: TimeSpan.Zero),
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer) => configuration.WriteTo.NamedPipeServer(name, sessionRunner: runner, drainTimeout: TimeSpan.Zero),
            _ => configuration.WriteTo.NamedPipe(WaitForeverAsync, sessionRunner: runner, drainTimeout: TimeSpan.Zero)
        };
        var logger = configuration.CreateLogger();
        var token = await sessionToken.Task.WaitAsync(TestCancellationToken);
        logger.Error("undeliverable");

        var disposing = logger.DisposeAsync();

        //Any other limit would leave the session running until the limit had passed
        Assert.True(token.IsCancellationRequested);
        await disposing;
    }


    [Fact]
    public void Sink_WithANegativeTimeLimit_ShouldBeRejected()
    {
        //This includes Timeout.InfiniteTimeSpan, which would let disposing hang
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new NamedPipeSink(WaitForeverAsync, null, null, 100, drainTimeout: Timeout.InfiniteTimeSpan));
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(0)]
    [InlineData(100_000)]
    public async Task Emit_FromSeveralThreads_ShouldWriteEveryEventOnce(int capacity)
    {
        const int threads = 8;
        const int eventsPerThread = 500;
        using var pipes = await ConnectedPipes.CreateAsync();
        await using var sink = new NamedPipeSink(_ => new ValueTask<PipeStream>(pipes.SinkEnd), null, null, capacity);
        var expected = Enumerable.Range(0, threads * eventsPerThread).Select(x => x.ToString()).ToList();

        using var start = new Barrier(threads);
        var emitters = Enumerable.Range(0, threads).Select(thread => new Thread(() => {
            start.SignalAndWait();
            for (var i = 0; i < eventsPerThread; i++) {
                sink.Emit(CreateEvent(expected[thread * eventsPerThread + i]));
            }
        })).ToList();
        emitters.ForEach(x => x.Start());

        var received = new List<string>();
        while (received.Count < expected.Count) {
            received.Add(await pipes.ReadEventAsync());
        }
        emitters.ForEach(x => x.Join());

        Assert.Equal(expected.Order(), received.Order());
    }


    private static async ValueTask<PipeStream> WaitForeverAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new IOException("Unreachable");
    }
}
