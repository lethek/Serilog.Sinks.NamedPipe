namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// Why the reader skipped a line or message.
/// </summary>
public enum SkippedLineReason
{
    /// <summary>It was longer than <see cref="NamedPipeReaderOptions.MaxLineLength"/>.</summary>
    TooLong,

    /// <summary>It could not be parsed as a log event. Only reported when reading log events.</summary>
    NotLogEvent,
}


/// <summary>
/// Describes a line or message which the reader skipped.
/// </summary>
public sealed class SkippedLine
{
    internal SkippedLine(SkippedLineReason reason, string? text = null, Exception? exception = null)
    {
        Reason = reason;
        Text = text;
        Exception = exception;
    }


    /// <summary>Why it was skipped.</summary>
    public SkippedLineReason Reason { get; }

    /// <summary>The skipped text, or <see langword="null"/> if the reason is <see cref="SkippedLineReason.TooLong"/>.</summary>
    public string? Text { get; }

    /// <summary>The parsing error, or <see langword="null"/> if the reason is <see cref="SkippedLineReason.TooLong"/>.</summary>
    public Exception? Exception { get; }
}
