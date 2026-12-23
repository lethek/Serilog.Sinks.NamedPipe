namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>One wait requested from a <see cref="ControlledTimeProvider"/>.</summary>
internal sealed class ControlledWait(TimeSpan duration, Action complete) : ITimer
{
    public TimeSpan Duration { get; } = duration;
    public void Complete() => complete();
    public bool Change(TimeSpan dueTime, TimeSpan period) => true;
    public void Dispose() { }
    public ValueTask DisposeAsync() => default;
}
