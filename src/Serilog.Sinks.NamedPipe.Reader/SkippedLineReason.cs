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
