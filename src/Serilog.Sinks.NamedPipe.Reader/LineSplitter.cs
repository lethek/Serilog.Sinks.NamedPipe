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
    /// <param name="chars">The buffer of decoded characters.</param>
    /// <param name="count">The number of characters in the buffer.</param>
    /// <param name="position">The next character to consume.</param>
    /// <param name="line">The line, or <see langword="null"/> for one which is too long. That is returned as soon as it passes
    /// the limit, and the rest of it is discarded.</param>
    /// <returns><see langword="false"/> once the buffer is used up.</returns>
    public bool TryReadLine(char[] chars, int count, ref int position, out string? line)
    {
        line = null;

        while (position < count) {
            if (_afterCarriageReturn) {
                _afterCarriageReturn = false;
                if (chars[position] == '\n') {
                    position++;
                    continue;
                }
            }

            var start = position;
            var end = chars.AsSpan(start, count - start).IndexOfAny('\r', '\n');
            var ended = end >= 0;
            var length = ended ? end : count - start;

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
            } else {
                _line.Append(chars, start, length);
                if (ended) {
                    line = TakeLine();
                    return true;
                }
            }
        }

        return false;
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
