using System.Text;


namespace Serilog.Sinks.NamedPipe;

internal sealed class CoalescingStreamWriter(Stream stream, Encoding encoding, bool leaveOpen = false) : TextWriter
{
    public override Encoding Encoding { get; } = encoding;


    public override void Write(char value)
        => _buffer.Append(value);


    public override void Write(string? value)
        => _buffer.Append(value);


    public override void Write(char[] buffer, int index, int count)
        => _buffer.Append(buffer, index, count);


#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
    public override void Write(ReadOnlySpan<char> buffer)
        => _buffer.Append(buffer);
#endif


    /// <summary>Throws away anything that has not been written to the stream.</summary>
    public void Discard()
    {
        _buffer.Clear();
        _encoded = null;
    }


    /// <summary>Encodes the buffered text ready for the next write, so that an encoding failure is thrown before any write.</summary>
    public void Encode()
    {
        if (_buffer.Length > 0) {
            _encoded = Encoding.GetBytes(_buffer.ToString());
            _buffer.Clear();
        }
    }


    //The flush methods do nothing, because the formatter is given this writer and must not be able to write part of an
    //event to the stream. Only WriteBufferedAsync writes to it.
    public override void Flush() { }



    public override Task WriteAsync(char value)
    {
        _buffer.Append(value);
        return Task.CompletedTask;
    }


    public override Task WriteAsync(string? value)
    {
        _buffer.Append(value);
        return Task.CompletedTask;
    }


    public override Task FlushAsync()
        => Task.CompletedTask;


#if NET8_0_OR_GREATER
    public override Task FlushAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;
#endif


    /// <summary>Writes everything buffered to the stream in a single write.</summary>
    public async Task WriteBufferedAsync(CancellationToken cancellationToken)
    {
        Encode();
        if (_encoded is not { } bytes) {
            return;
        }

#if NETSTANDARD2_1_OR_GREATER || NETCOREAPP3_1_OR_GREATER
        await stream.WriteAsync(bytes.AsMemory(), cancellationToken).ConfigureAwait(false);
#else
        await stream.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
#endif
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        _encoded = null;
    }


    protected override void Dispose(bool disposing)
    {
        if (disposing && !leaveOpen) {
            stream.Dispose();
        }
        base.Dispose(disposing);
    }


    private readonly StringBuilder _buffer = new();
    private byte[]? _encoded;
}