namespace Serilog.Sinks.NamedPipe;


/// <summary>
/// <para>Runs the sessions of a <see cref="NamedPipeSink"/>, and so decides how it retries.</para>
/// <para>
/// A session is the whole life of one connection. It calls the <see cref="PipeStreamFactory"/>, writes queued events until
/// the pipe breaks or the sink is disposed, then disposes the pipe. The runner may call <paramref name="session"/> as often
/// as it likes, but only one call may be running at a time, because the queue has a single reader.
/// </para>
/// <para>How a session ends says what happened:</para>
/// <list type="bullet">
/// <item><description>It could not connect: it throws.</description></item>
/// <item><description>It connected, but the pipe closed or broke before any event was written: it throws.</description></item>
/// <item><description>It wrote at least one event, then the pipe closed or broke: it returns normally.</description></item>
/// <item><description>The sink was disposed: it throws <see cref="OperationCanceledException"/>.</description></item>
/// </list>
/// <para>
/// A session is long-lived and can last for days, so do not put a timeout around it (such as a Polly timeout strategy):
/// that would cut off a healthy connection.
/// </para>
/// <para>
/// The sink also has its own backoff between runs. If a run ends without writing an event, for any reason, the sink waits
/// before the next run. The wait starts at 100 ms, doubles each time up to 30 seconds, and resets once an event is written.
/// </para>
/// </summary>
/// <param name="session">Runs one session. Disposing the sink ends it, whichever token is passed to it.</param>
/// <param name="cancellationToken">Cancelled once a disposing sink has written what was queued, or its drain time limit has
/// passed.</param>
/// <returns>A task that completes when the runner has finished this run.</returns>
public delegate ValueTask PipeSessionRunner(
    Func<CancellationToken, ValueTask> session,
    CancellationToken cancellationToken);
