using System.Threading.Channels;


namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>A clock that records each requested wait and completes it only when the test says so.</summary>
internal sealed class ControlledTimeProvider : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var wait = new Wait(dueTime, () => callback(state));
        _waits.Writer.TryWrite(wait);
        return wait;
    }


    public ValueTask<Wait> NextWaitAsync()
        => _waits.Reader.ReadAsync(TestContext.Current.CancellationToken);


    internal sealed class Wait(TimeSpan duration, Action complete) : ITimer
    {
        public TimeSpan Duration { get; } = duration;
        public void Complete() => complete();
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }


    private readonly Channel<Wait> _waits = Channel.CreateUnbounded<Wait>();
}
