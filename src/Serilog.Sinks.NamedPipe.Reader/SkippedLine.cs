namespace Serilog.Sinks.NamedPipe.Reader;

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

    /// <summary>The skipped text. Only set when the reason is <see cref="SkippedLineReason.NotLogEvent"/>.</summary>
    public string? Text { get; }

    /// <summary>The parsing or decoding error, or <see langword="null"/> if the reason is <see cref="SkippedLineReason.TooLong"/>.</summary>
    public Exception? Exception { get; }
}
