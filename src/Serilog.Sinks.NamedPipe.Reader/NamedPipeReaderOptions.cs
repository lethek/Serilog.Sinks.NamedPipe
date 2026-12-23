namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// Options for <see cref="NamedPipeAsyncReader"/>. The reader takes a copy of the values when it is created.
/// </summary>
public class NamedPipeReaderOptions
{
    /// <summary>
    /// <para>The longest line or message the reader accepts, counted in decoded characters. The default is 1,048,576.</para>
    /// <para>A longer one is discarded as it arrives and reported to <see cref="OnLineSkipped"/>. In
    /// <see cref="E:PipeTransmissionMode.Message"/> mode the count covers the whole message, including any line endings in it.</para>
    /// </summary>
    public int MaxLineLength {
        get => _maxLineLength;
        set => _maxLineLength = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "The maximum line length must be greater than zero.");
    }


    /// <summary>
    /// <para>Called for each line or message which the reader skips. Reading then continues.</para>
    /// <para>It runs as part of the enumeration, and an exception thrown by it reaches the caller of the enumeration.</para>
    /// </summary>
    public Action<SkippedLine>? OnLineSkipped { get; set; }


    private int _maxLineLength = 1024 * 1024;
}
