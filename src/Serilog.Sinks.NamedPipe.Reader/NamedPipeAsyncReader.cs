using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Text;

using Serilog.Events;
using Serilog.Formatting.Compact.Reader;


namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// Provides functionality for reading log events asynchronously from a named pipe.
/// </summary>
public class NamedPipeAsyncReader
{
    /// <summary>
    /// Enumerates all log events asynchronously from a named pipe. When deserializing, this method assumes that each log event was formatted using the
    /// CompactJsonFormatter (which is the default formatter used by NamedPipeSink).
    /// </summary>
    /// <param name="factory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe. The default is UTF-8 without BOM.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields Serilog <see cref="LogEvent"/> instances.</returns>
    public static IAsyncEnumerable<LogEvent> ReadAllLogEventsAsync(PipeStreamFactory factory, Encoding? encoding = null, CancellationToken cancellationToken = default)
        => new NamedPipeAsyncReader(factory, encoding).ReadAllLogEventsAsync(cancellationToken);


    /// <summary>
    /// Enumerates all log events asynchronously from a named pipe, skipping lines/messages which are too long or are not log events.
    /// </summary>
    /// <param name="factory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe, or <see langword="null"/> for UTF-8 without BOM.</param>
    /// <param name="options">The line length limit, and the callback for skipped lines.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields Serilog <see cref="LogEvent"/> instances.</returns>
    public static IAsyncEnumerable<LogEvent> ReadAllLogEventsAsync(PipeStreamFactory factory, Encoding? encoding, NamedPipeReaderOptions options, CancellationToken cancellationToken = default)
        => new NamedPipeAsyncReader(factory, encoding, options).ReadAllLogEventsAsync(cancellationToken);


    /// <summary>
    /// <para>Enumerates all lines/messages asynchronously from a named pipe.</para>
    /// </summary>
    /// <param name="factory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe. The default is UTF-8 without BOM.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields lines/messages read from the named pipe.</returns>
    public static IAsyncEnumerable<string> ReadAllLinesAsync(PipeStreamFactory factory, Encoding? encoding = null, CancellationToken cancellationToken = default)
        => new NamedPipeAsyncReader(factory, encoding).ReadAllLinesAsync(cancellationToken);


    /// <summary>
    /// Enumerates all lines/messages asynchronously from a named pipe, skipping those which are too long.
    /// </summary>
    /// <param name="factory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe, or <see langword="null"/> for UTF-8 without BOM.</param>
    /// <param name="options">The line length limit, and the callback for skipped lines.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields lines/messages read from the named pipe.</returns>
    public static IAsyncEnumerable<string> ReadAllLinesAsync(PipeStreamFactory factory, Encoding? encoding, NamedPipeReaderOptions options, CancellationToken cancellationToken = default)
        => new NamedPipeAsyncReader(factory, encoding, options).ReadAllLinesAsync(cancellationToken);


    /// <summary>
    /// Enumerates all lines/messages asynchronously from a single connected pipe, until it closes.
    /// The caller keeps ownership of the pipe: it isn't disposed of here, and no other pipe is connected.
    /// On Windows, the pipe must have been created with <see cref="PipeOptions.Asynchronous"/> for reads to be asynchronous and cancellable.
    /// </summary>
    /// <param name="pipe">A connected pipe to read from.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe. The default is UTF-8 without BOM.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields lines/messages read from the pipe.</returns>
    public static IAsyncEnumerable<string> ReadAllLinesAsync(PipeStream pipe, Encoding? encoding = null, CancellationToken cancellationToken = default)
        => ReadAllLinesAsync(pipe, encoding, new NamedPipeReaderOptions(), cancellationToken);


    /// <summary>
    /// Enumerates all lines/messages asynchronously from a single connected pipe, until it closes, skipping those which are too long.
    /// The caller keeps ownership of the pipe: it isn't disposed of here, and no other pipe is connected.
    /// On Windows, the pipe must have been created with <see cref="PipeOptions.Asynchronous"/> for reads to be asynchronous and cancellable.
    /// </summary>
    /// <param name="pipe">A connected pipe to read from.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe, or <see langword="null"/> for UTF-8 without BOM.</param>
    /// <param name="options">The line length limit, and the callback for skipped lines.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields lines/messages read from the pipe.</returns>
    public static IAsyncEnumerable<string> ReadAllLinesAsync(PipeStream pipe, Encoding? encoding, NamedPipeReaderOptions options, CancellationToken cancellationToken = default)
    {
        if (pipe == null) {
            throw new ArgumentNullException(nameof(pipe));
        }
        return new NamedPipeAsyncReader(encoding, options).ReadPipeAsync(pipe, cancellationToken);
    }


    /// <summary>
    /// Enumerates all log events asynchronously from a single connected pipe, until it closes. When deserializing, this method assumes that each log
    /// event was formatted using the CompactJsonFormatter (which is the default formatter used by NamedPipeSink).
    /// The caller keeps ownership of the pipe: it isn't disposed of here, and no other pipe is connected.
    /// On Windows, the pipe must have been created with <see cref="PipeOptions.Asynchronous"/> for reads to be asynchronous and cancellable.
    /// </summary>
    /// <param name="pipe">A connected pipe to read from.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe. The default is UTF-8 without BOM.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields Serilog <see cref="LogEvent"/> instances.</returns>
    public static IAsyncEnumerable<LogEvent> ReadAllLogEventsAsync(PipeStream pipe, Encoding? encoding = null, CancellationToken cancellationToken = default)
        => ReadAllLogEventsAsync(pipe, encoding, new NamedPipeReaderOptions(), cancellationToken);


    /// <summary>
    /// Enumerates all log events asynchronously from a single connected pipe, until it closes, skipping lines/messages which are too long or are not
    /// log events. The caller keeps ownership of the pipe: it isn't disposed of here, and no other pipe is connected.
    /// On Windows, the pipe must have been created with <see cref="PipeOptions.Asynchronous"/> for reads to be asynchronous and cancellable.
    /// </summary>
    /// <param name="pipe">A connected pipe to read from.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe, or <see langword="null"/> for UTF-8 without BOM.</param>
    /// <param name="options">The line length limit, and the callback for skipped lines.</param>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields Serilog <see cref="LogEvent"/> instances.</returns>
    public static IAsyncEnumerable<LogEvent> ReadAllLogEventsAsync(PipeStream pipe, Encoding? encoding, NamedPipeReaderOptions options, CancellationToken cancellationToken = default)
    {
        if (pipe == null) {
            throw new ArgumentNullException(nameof(pipe));
        }
        var reader = new NamedPipeAsyncReader(encoding, options);
        return reader.ParseLogEventsAsync(reader.ReadPipeAsync(pipe, cancellationToken), cancellationToken);
    }


    /// <summary>
    /// Initializes a new instance of the <see cref="NamedPipeAsyncReader"/> class.
    /// </summary>
    /// <param name="pipeStreamFactory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe. The default is UTF-8 without BOM.</param>
    public NamedPipeAsyncReader(PipeStreamFactory pipeStreamFactory, Encoding? encoding = null)
        : this(pipeStreamFactory, encoding, new NamedPipeReaderOptions()) { }


    /// <summary>
    /// Initializes a new instance of the <see cref="NamedPipeAsyncReader"/> class with options.
    /// </summary>
    /// <param name="pipeStreamFactory">A factory method for creating a <see cref="PipeStream"/> and opening its connection.</param>
    /// <param name="encoding">Character encoding to use when reading from a named pipe, or <see langword="null"/> for UTF-8 without BOM.</param>
    /// <param name="options">The line length limit, and the callback for skipped lines.</param>
    public NamedPipeAsyncReader(PipeStreamFactory pipeStreamFactory, Encoding? encoding, NamedPipeReaderOptions options)
        : this(encoding, options)
        => _pipeStreamFactory = pipeStreamFactory ?? throw new ArgumentNullException(nameof(pipeStreamFactory));


    //For reading a connected pipe, which needs no factory
    private NamedPipeAsyncReader(Encoding? encoding, NamedPipeReaderOptions options)
    {
        _encoding = encoding ?? DefaultEncoding;
        if (options == null) {
            throw new ArgumentNullException(nameof(options));
        }
        _maxLineLength = options.MaxLineLength;
        _onLineSkipped = options.OnLineSkipped;
    }


    /// <summary>
    /// Enumerates all log events asynchronously from a named pipe. When deserializing, this method assumes that each log event was formatted using the
    /// CompactJsonFormatter (which is the default formatter used by NamedPipeSink).
    /// Lines/messages which are too long or are not log events are skipped and reported to <see cref="NamedPipeReaderOptions.OnLineSkipped"/>.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the operation.</param>
    /// <returns>An asynchronous enumerable that yields Serilog <see cref="LogEvent" /> instances deserialized from a named pipe.</returns>
    public IAsyncEnumerable<LogEvent> ReadAllLogEventsAsync(CancellationToken cancellationToken = default)
        => ParseLogEventsAsync(ReadAllLinesAsync(cancellationToken), cancellationToken);


    //Reports and skips the lines/messages which aren't log events
    private async IAsyncEnumerable<LogEvent> ParseLogEventsAsync(IAsyncEnumerable<string> lines, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var msg in lines.WithCancellation(cancellationToken).ConfigureAwait(false)) {
            LogEvent logEvent;
            try {
                logEvent = LogEventReader.ReadFromString(msg);
            } catch (Exception ex) {
                _onLineSkipped?.Invoke(new SkippedLine(SkippedLineReason.NotLogEvent, msg, ex));
                continue;
            }
            yield return logEvent;
        }
    }


    /// <summary>
    /// <para>Enumerates all lines/messages asynchronously from a named pipe.</para>
    /// <para>Under default conditions, each string returned will correspond to a single raw JSON formatted log event.</para>
    /// <para>If the pipe is using <see cref="E:PipeTransmissionMode.Message"/> transmission mode this is guaranteed, however
    /// that mode is only available on Windows systems.</para>
    /// <para>If the pipe is using the default <see cref="E:PipeTransmissionMode.Byte"/> transmission mode AND the sink was
    /// configured with a custom formatter which doesn't escape newline characters, then strings returned by this method may not
    /// always correspond to a single log event. In this case, the caller is responsible for parsing the returned strings into
    /// whatever format is required.</para>
    /// <para>Lines/messages longer than <see cref="NamedPipeReaderOptions.MaxLineLength"/> are skipped and reported to
    /// <see cref="NamedPipeReaderOptions.OnLineSkipped"/>.</para>
    /// </summary>
    /// <param name="cancellationToken">The cancellation token that can be used to cancel the read operation.</param>
    /// <returns>An asynchronous enumerable that yields lines/messages read from a named pipe.</returns>
    public async IAsyncEnumerable<string> ReadAllLinesAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (!cancellationToken.IsCancellationRequested) {
#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
            var pipe = await _pipeStreamFactory!(cancellationToken).ConfigureAwait(false);
            await using var pipeDisposable = pipe.ConfigureAwait(false);
#else
            using var pipe = await _pipeStreamFactory!(cancellationToken).ConfigureAwait(false);
#endif

            await foreach (var line in ReadPipeAsync(pipe, cancellationToken).ConfigureAwait(false)) {
                yield return line;
            }
        }
    }


    //Reads one pipe until it closes, reporting the lines/messages which are too long
    private async IAsyncEnumerable<string> ReadPipeAsync(PipeStream pipe, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var lines = pipe.ReadMode == PipeTransmissionMode.Message
            ? ReadMessagesAsync(pipe, cancellationToken)
            : ReadLinesAsync(pipe, cancellationToken);

        await foreach (var line in lines.ConfigureAwait(false)) {
            if (line != null) {
                yield return line;
            } else {
                _onLineSkipped?.Invoke(new SkippedLine(SkippedLineReason.TooLong));
            }
        }
    }


    //Yields null in place of a line which is too long
    private async IAsyncEnumerable<string?> ReadLinesAsync(PipeStream pipe, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bytes = new byte[BufferSize];
        var chars = new char[_encoding.GetMaxCharCount(BufferSize)];
        var decoder = _encoding.GetDecoder();
        var splitter = new LineSplitter(_maxLineLength);
        var expectPreamble = _encoding.GetPreamble().Length > 0;
        //A decoder which throws doesn't say which line the invalid bytes were in, and can't carry on from where it was. So an
        //encoding which throws has its bytes recorded instead, and is decoded in pieces small enough to tell the line.
        DecodingErrorRecorder? errors = null;
        if (_encoding.DecoderFallback is DecoderExceptionFallback) {
            decoder.Fallback = errors = new DecodingErrorRecorder();
        }

        var open = true;
        while (open) {
            var bytesRead = pipe.IsConnected
                ? await pipe.ReadAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false)
                : 0;
            //The last time round decodes nothing, but flushes a character which the pipe closed partway through
            open = bytesRead > 0;

            var offset = 0;
            do {
                var length = errors == null ? bytesRead : NextPieceLength(bytes.AsSpan(offset, bytesRead - offset));
                var count = decoder.GetChars(bytes, offset, length, chars, 0, flush: !open);
                offset += length;

                //The invalid bytes come before the characters decoded along with them, which may end their line
                if (errors?.Take() is { } error && splitter.DiscardLine()) {
                    _onLineSkipped?.Invoke(new SkippedLine(SkippedLineReason.InvalidEncoding, exception: error));
                }

                var position = 0;
                if (expectPreamble && count > 0) {
                    expectPreamble = false;
                    position = chars[0] == '\uFEFF' ? 1 : 0;
                }

                while (splitter.TryReadLine(chars.AsSpan(0, count), ref position, out var line)) {
                    yield return line;
                    cancellationToken.ThrowIfCancellationRequested();
                }
            } while (offset < bytesRead);
        }

        if (splitter.TakeUnfinishedLine() is { } lastLine) {
            yield return lastLine;
        }
    }


    //How many of the bytes can be decoded before looking for invalid ones. In UTF-8 the bytes of a line ending are never
    //part of another character, so a piece can run to the next one. Other encodings are taken a byte at a time.
    private int NextPieceLength(ReadOnlySpan<byte> bytes)
    {
        const int utf8CodePage = 65001;
        if (_encoding.CodePage != utf8CodePage) {
            return Math.Min(1, bytes.Length);
        }
        var end = bytes.IndexOfAny((byte)'\r', (byte)'\n');
        return end < 0 ? bytes.Length : end + 1;
    }


    //Yields null in place of a message which is too long
    private async IAsyncEnumerable<string?> ReadMessagesAsync(PipeStream pipe, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var bytes = new byte[BufferSize];
        var chars = new char[_encoding.GetMaxCharCount(BufferSize)];
        var decoder = _encoding.GetDecoder();
        var message = new StringBuilder();

        while (pipe.IsConnected) {
            var skipping = false;
            do {
                var bytesRead = await pipe.ReadAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
                if (bytesRead == 0) {
                    break;
                }

                int count;
                try {
                    count = decoder.GetChars(bytes, 0, bytesRead, chars, 0, pipe.IsMessageComplete);
                } catch (DecoderFallbackException ex) {
                    //Only an encoding which throws on invalid bytes gets here
                    decoder.Reset();
                    if (!skipping) {
                        skipping = true;
                        message.Clear();
                        _onLineSkipped?.Invoke(new SkippedLine(SkippedLineReason.InvalidEncoding, exception: ex));
                    }
                    continue;
                }
                if (skipping) {
                    continue;
                }

                if (count > _maxLineLength - message.Length) {
                    skipping = true;
                    message.Clear();
                    yield return null;
                } else {
                    message.Append(chars, 0, count);
                }
            } while (!pipe.IsMessageComplete);

            if (message.Length > 0) {
                yield return message.ToString();
                message.Clear();
            }
        }
    }


    private readonly PipeStreamFactory? _pipeStreamFactory;
    private readonly Encoding _encoding;
    private readonly int _maxLineLength;
    private readonly Action<SkippedLine>? _onLineSkipped;


    private static readonly Encoding DefaultEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private const int BufferSize = 4096;
}
