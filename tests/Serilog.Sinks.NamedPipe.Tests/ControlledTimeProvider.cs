using System.Threading.Channels;


namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>A clock that records each requested wait and completes it only when the test says so.</summary>
internal sealed class ControlledTimeProvider : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var wait = new ControlledWait(dueTime, () => callback(state));
        _waits.Writer.TryWrite(wait);
        return wait;
    }


    public ValueTask<ControlledWait> NextWaitAsync()
        => _waits.Reader.ReadAsync(TestContext.Current.CancellationToken);


    private readonly Channel<ControlledWait> _waits = Channel.CreateUnbounded<ControlledWait>();
}
