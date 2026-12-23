// ReSharper disable EventNeverSubscribedTo.Global
using System.IO.Pipes;
using System.Text;
using System.Threading.Channels;

using Serilog.Core;
using Serilog.Debugging;
using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;


namespace Serilog.Sinks.NamedPipe;

/// <summary>
/// A destination for log events that writes to a named pipe.
/// </summary>
public class NamedPipeSink : ILogEventSink, IDisposable
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
    , IAsyncDisposable
#endif
{
    internal NamedPipeSink(PipeStreamFactory pipeFactory, Encoding? encoding, ITextFormatter? formatter, int capacity, PipeSessionRunner? sessionRunner = null, TimeProvider? timeProvider = null, TimeSpan? drainTimeout = null)
    {
        _drainTimeout = drainTimeout ?? DefaultDrainTimeout;
        if (_drainTimeout < TimeSpan.Zero || _drainTimeout.TotalMilliseconds > Int32.MaxValue) {
            throw new ArgumentOutOfRangeException(nameof(drainTimeout), drainTimeout, "The drain time limit must be zero or more, and no more than Int32.MaxValue milliseconds.");
        }
        PipeFactory = pipeFactory;
        SessionRunner = sessionRunner ?? (static (session, cancellationToken) => session(cancellationToken));
        Clock = timeProvider ?? TimeProvider.System;
        Encoding = encoding ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Formatter = formatter ?? new CompactJsonFormatter();

        LogChannel = capacity > 0
            ? Channel.CreateBounded<LogEvent>(new BoundedChannelOptions(capacity) {
                //Nothing waits for space, because only TryWrite is used. It returns false when full, whereas DropWrite
                //would drop the event and return true.
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = true
            })
            : Channel.CreateUnbounded<LogEvent>(new UnboundedChannelOptions {
                SingleReader = true
            });

        _sinkToken = SinkCancellation.Token;
        Worker = Task.Factory.StartNew(
            StartAsyncMessagePump,
            _sinkToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        ).Unwrap();
    }


    /// <summary>Occurs when the message pump is stopped and no more log events will be written to the named pipe.</summary>
    public event NamedPipeSinkEventHandler? OnMessagePumpStopped;

    /// <summary>Occurs when an error is thrown while running the message pump.</summary>
    public event NamedPipeSinkErrorEventHandler? OnMessagePumpError;

    /// <summary>Occurs when the <see cref="PipeStream"/> is connected.</summary>
    public event NamedPipeSinkEventHandler<PipeStream>? OnPipeConnected;

    /// <summary>Occurs when the <see cref="PipeStream"/> is unexpectedly broken, e.g. because the other end of the pipe was closed.</summary>
    public event NamedPipeSinkEventHandler<PipeStream>? OnPipeBroken;

    /// <summary>Occurs when the <see cref="PipeStream"/> is disconnected for any reason, e.g. because the other end of the pipe was closed, or because the sink is being disposed.</summary>
    public event NamedPipeSinkEventHandler<PipeStream>? OnPipeDisconnected;

    /// <summary>Occurs when a log event is successfully queued for writing to the named pipe.</summary>
    public event NamedPipeSinkEventHandler<LogEvent>? OnQueueSuccess;

    /// <summary>Occurs when the queueing of a log event fails, e.g. because the internal buffer is full.</summary>
    public event NamedPipeSinkEventHandler<LogEvent>? OnQueueFailure;

    /// <summary>Occurs when a write to the named pipe succeeds.</summary>
    public event NamedPipeSinkEventHandler<LogEvent>? OnWriteSuccess;

    /// <summary>Occurs when a write to the named pipe fails.</summary>
    public event NamedPipeSinkErrorEventHandler<LogEvent>? OnWriteFailure;


    ///<inheritdoc />
    public void Emit(LogEvent logEvent)
    {
        if (LogChannel.Writer.TryWrite(logEvent)) {
            OnQueueSuccess?.Invoke(this, logEvent);
        } else {
            OnQueueFailure?.Invoke(this, logEvent);
        }
    }


    ///<inheritdoc />
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }


    ///<inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await DisposeAsyncCore().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }


    ///<inheritdoc cref="IDisposable.Dispose" />
    protected virtual void Dispose(bool disposing)
    {
        if (_isDisposed) {
            return;
        }

        if (disposing) {
            try {
                var stopping = DrainThenCancelAsync();
                if (_isInPump.Value) {
                    //A handler run by the pump cannot wait for the pump, which carries on draining after this returns.
                    //The sink is not marked as disposed, so that disposing of it again waits for that.
                    return;
                }
                stopping.GetAwaiter().GetResult();
            } catch {
                //Ignored
            }
        }

        _isDisposed = true;
    }


    /// <summary>
    /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources asynchronously.
    /// </summary>
    /// <returns>A task that represents the asynchronous dispose operation.</returns>
    protected virtual async ValueTask DisposeAsyncCore()
    {
        if (_isDisposed) {
            return;
        }

        var stopping = DrainThenCancelAsync();
        if (_isInPump.Value) {
            return;
        }
        await stopping.ConfigureAwait(false);

        //Gives the pump time to release the pipe, but a factory or session runner may ignore its token and never return
        using var limit = new CancellationTokenSource();
        await Task.WhenAny(Worker, DelayAsync(StopTimeout, limit.Token)).ConfigureAwait(false);
        limit.Cancel();

        _isDisposed = true;
    }


    private async Task DrainThenCancelAsync()
    {
        await DrainAsync().ConfigureAwait(false);
        CancelOffThread(SinkCancellation);
    }


    /// <summary>Stops events being queued, then waits until the queued ones are written or the time limit passes.</summary>
    private async Task DrainAsync()
    {
        LogChannel.Writer.TryComplete();
        if (_drainTimeout == TimeSpan.Zero || LogChannel.Reader.Completion.IsCompleted) {
            return;
        }

        using var limit = new CancellationTokenSource();
        var timeLimit = DelayAsync(_drainTimeout, limit.Token);
        CancelOffThread(_disposing);
        await Task.WhenAny(Worker, timeLimit).ConfigureAwait(false);
        limit.Cancel();
    }


    /// <summary>
    /// Cancels without running the cancellation callbacks on the calling thread. They, and whatever resumes inline from them,
    /// include the caller's code, which could block the thread that is disposing of the sink past its time limit.
    /// </summary>
    private static void CancelOffThread(CancellationTokenSource source)
#if NET8_0_OR_GREATER
        => _ = source.CancelAsync();
#else
        => _ = Task.Run(source.Cancel);
#endif


    private async Task StartAsyncMessagePump()
    {
        //Flows to everything the pump calls, including the caller's event handlers
        _isInPump.Value = true;
        try {
            while (!_sinkToken.IsCancellationRequested) {
                var writtenBefore = _eventsWritten;
                try {
                    await SessionRunner(RunSessionAsync, _sinkToken).ConfigureAwait(false);

                } catch (Exception ex) when (!_sinkToken.IsCancellationRequested) {
                    SelfLog.WriteLine($"Error in message-pump (pump may retry and continue): {ex}");
                    OnMessagePumpError?.Invoke(this, ex);
                }

                if (_eventsWritten == writtenBefore) {
                    await BackOffAsync().ConfigureAwait(false);
                    _retryDelay = TimeSpan.FromTicks(Math.Min(_retryDelay.Ticks * 2, MaxRetryDelay.Ticks));
                }
            }

        } catch (Exception ex) when (ex is not OperationCanceledException) {
            SelfLog.WriteLine($"Fatal error in message-pump (pump will terminate): {ex}");
            OnMessagePumpError?.Invoke(this, ex);

        } finally {
            OnMessagePumpStopped?.Invoke(this);
        }
    }


    /// <summary>
    /// The sink's own wait between runs. Disposing ends one such wait, the current or the next, so that another attempt is
    /// made to write what is queued.
    /// </summary>
    private async Task BackOffAsync()
    {
        var disposingToken = _hasDisposingEndedAWait ? CancellationToken.None : _disposing.Token;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_sinkToken, disposingToken);
        try {
            await DelayAsync(_retryDelay, linked.Token).ConfigureAwait(false);
        } catch (OperationCanceledException) when (!_sinkToken.IsCancellationRequested) {
            _hasDisposingEndedAWait = true;
        }
    }


    /// <summary>One session, as described by <see cref="PipeSessionRunner"/>.</summary>
    private async ValueTask RunSessionAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _isSessionRunning, 1) != 0) {
            throw new InvalidOperationException("A session is already running, and the queue can only have one reader.");
        }

        try {
            //The runner may pass a token of its own, so disposing of the sink has to cancel the session too
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(_sinkToken, cancellationToken);
            try {
                await WriteToPipeAsync(linked.Token).ConfigureAwait(false);
            } catch (Exception ex) when (ex is not OperationCanceledException && _sinkToken.IsCancellationRequested) {
                throw new OperationCanceledException("The sink was disposed.", ex, _sinkToken);
            }
            if (LogChannel.Reader.Completion.IsCompleted) {
                //Disposing, and everything queued has been written, so no more sessions are needed
                SinkCancellation.Cancel();
            }
            _sinkToken.ThrowIfCancellationRequested();

        } finally {
            Interlocked.Exchange(ref _isSessionRunning, 0);
        }
    }


    private async ValueTask WriteToPipeAsync(CancellationToken cancellationToken)
    {
        var writtenBefore = _eventsWritten;
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
        var pipe = await PipeFactory(cancellationToken).ConfigureAwait(false);
        await using var pipeDisposable = pipe.ConfigureAwait(false);
#else
        using var pipe = await PipeFactory(cancellationToken).ConfigureAwait(false);
#endif
        try {
            OnPipeConnected?.Invoke(this, pipe);

            //A single emitted LogEvent may require several writes (depending on the Formatter). CoalescingStreamWriter
            //allows us to batch those writes into a single write that occurs when we call WriteBufferedAsync.
            //It's desirable to write a LogEvent in a single write when the underlying named-pipe is operating in the
            //PipeTransmissionMode.Message mode. If we don't use a single write per LogEvent, the reader at the other
            //end of the named-pipe may have difficulty determining where one LogEvent ends and another begins.
            var writer = new CoalescingStreamWriter(pipe, Encoding, leaveOpen: true);

            while (pipe.IsConnected && await LogChannel.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false)) {
                if (LogChannel.Reader.TryPeek(out var logEvent)) {
                    try {
                        //Write the LogEvent to the CoalescingTextWriter
                        Formatter.Format(logEvent, writer);
                        //Encoding is the caller's code too, and can reject what was formatted
                        writer.Encode();
                    } catch (Exception ex) {
                        //This event can never be written, so drop it rather than block the events behind it
                        writer.Discard();
                        LogChannel.Reader.TryRead(out _);
                        SelfLog.WriteLine($"Failed to format or encode a log event, which has been dropped: {ex}");
                        OnWriteFailure?.Invoke(this, logEvent, ex);
                        continue;
                    }

                    try {
                        //Write the entire logEvent to the pipe using a single Write
                        await writer.WriteBufferedAsync(cancellationToken).ConfigureAwait(false);

                        //Now logEvent has been successfully written to the pipe, we can remove it from the queue
                        LogChannel.Reader.TryRead(out _);
                        _eventsWritten++;
                        _retryDelay = InitialRetryDelay;

                        //Notify listeners that the write was successful
                        OnWriteSuccess?.Invoke(this, logEvent);

                    } catch (Exception ex) {
                        SelfLog.WriteLine($"Write failure: {ex}");
                        OnWriteFailure?.Invoke(this, logEvent, ex);
                        throw;
                    }
                }
            }

        } catch (Exception ex) when (ex is not OperationCanceledException) {
            OnPipeBroken?.Invoke(this, pipe);
            if (_eventsWritten == writtenBefore) {
                throw;
            }
            return;

        } finally {
            OnPipeDisconnected?.Invoke(this, pipe);
        }

        if (_eventsWritten == writtenBefore && !LogChannel.Reader.Completion.IsCompleted) {
            throw new IOException("The pipe closed before any event was written to it.");
        }
    }


    private Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
#if NET8_0_OR_GREATER
        => Task.Delay(delay, Clock, cancellationToken);
#else
        => Clock.Delay(delay, cancellationToken);
#endif


    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);
    private TimeSpan _retryDelay = InitialRetryDelay;
    private static readonly TimeSpan DefaultDrainTimeout = TimeSpan.FromSeconds(2);
    private readonly TimeSpan _drainTimeout;
    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(1);
    //Neither this nor SinkCancellation is ever disposed: they have no timer or wait handle, and the pump or their callbacks
    //may still be using them after Dispose has returned
    private readonly CancellationTokenSource _disposing = new();
    private bool _hasDisposingEndedAWait;
    private readonly AsyncLocal<bool> _isInPump = new();
    private long _eventsWritten;
    private int _isSessionRunning;
    private readonly CancellationToken _sinkToken;


    internal readonly CancellationTokenSource SinkCancellation = new();
    internal readonly ITextFormatter Formatter;
    internal readonly Channel<LogEvent> LogChannel;
    internal readonly PipeStreamFactory PipeFactory;
    internal readonly Encoding Encoding;
    internal readonly Task Worker;
    internal readonly TimeProvider Clock;
    internal readonly PipeSessionRunner SessionRunner;


    private bool _isDisposed;
}
