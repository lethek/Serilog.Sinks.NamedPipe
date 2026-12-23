using System.Text;


namespace Serilog.Sinks.NamedPipe;

/// <summary>
/// The <see cref="TextWriter"/> given to the formatter. It only gathers what is written, so a formatter cannot write part of
/// an event to the pipe.
/// </summary>
internal sealed class FormatterBuffer(Encoding encoding) : TextWriter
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


    /// <summary>Returns what has been written, encoded, and empties the buffer.</summary>
    public byte[] TakeBytes()
    {
        var bytes = Encoding.GetBytes(_buffer.ToString());
        _buffer.Clear();
        return bytes;
    }


    /// <summary>Throws away what has been written.</summary>
    public void Clear()
        => _buffer.Clear();


    private readonly StringBuilder _buffer = new();
}
