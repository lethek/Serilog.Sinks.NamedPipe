using System.Text;

namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// Splits decoded characters into lines the way <see cref="StreamReader"/> does, without holding more than the maximum line length.
/// </summary>
internal sealed class LineSplitter(int maxLineLength)
{
    /// <summary>
    /// Consumes characters from <paramref name="position"/> until a line ends or goes over the limit.
    /// </summary>
    /// <param name="chars">The decoded characters.</param>
    /// <param name="position">The next character to consume.</param>
    /// <param name="line">The line, or <see langword="null"/> for one which is too long. That is returned as soon as it passes
    /// the limit, and the rest of it is discarded.</param>
    /// <returns><see langword="false"/> once the characters are used up.</returns>
    public bool TryReadLine(ReadOnlySpan<char> chars, ref int position, out string? line)
    {
        line = null;

        while (position < chars.Length) {
            if (_afterCarriageReturn) {
                _afterCarriageReturn = false;
                if (chars[position] == '\n') {
                    position++;
                    continue;
                }
            }

            var start = position;
            var end = chars.Slice(start).IndexOfAny('\r', '\n');
            var ended = end >= 0;
            var length = ended ? end : chars.Length - start;

            position += length;
            if (ended) {
                _afterCarriageReturn = chars[position++] == '\r';
            }

            if (_discarding) {
                _discarding = !ended;
            } else if (length > maxLineLength - _line.Length) {
                _line.Clear();
                _discarding = !ended;
                return true;
            } else if (ended && _line.Length == 0) {
                //The whole line is here, so it doesn't need gathering first
                line = chars.Slice(start, length).ToString();
                return true;
            } else {
#if NETSTANDARD2_0
                _line.Append(chars.Slice(start, length).ToArray());
#else
                _line.Append(chars.Slice(start, length));
#endif
                if (ended) {
                    line = TakeLine();
                    return true;
                }
            }
        }

        return false;
    }


    /// <summary>Throws away the line being read, including what follows up to its line ending.</summary>
    /// <returns><see langword="false"/> if it was already being thrown away.</returns>
    public bool DiscardLine()
    {
        var wasDiscarding = _discarding;
        _line.Clear();
        _afterCarriageReturn = false;
        _discarding = true;
        return !wasDiscarding;
    }


    /// <summary>Returns the last line if the input finished without a line ending, otherwise <see langword="null"/>.</summary>
    public string? TakeUnfinishedLine()
        => _line.Length > 0 ? TakeLine() : null;


    private string TakeLine()
    {
        var line = _line.ToString();
        _line.Clear();
        return line;
    }


    private readonly StringBuilder _line = new();
    private bool _afterCarriageReturn;
    private bool _discarding;
}
