using System.Text;

namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// The buffer of a <see cref="DecodingErrorRecorder"/>, which puts nothing in place of the invalid bytes.
/// </summary>
internal sealed class DecodingErrorRecorderBuffer(DecodingErrorRecorder recorder) : DecoderFallbackBuffer
{
    public override int Remaining => 0;


    public override bool Fallback(byte[] bytesUnknown, int index)
    {
        recorder.Record(bytesUnknown, index);
        return false;
    }


    public override char GetNextChar()
        => '\0';


    public override bool MovePrevious()
        => false;
}
