using System.Text;

namespace Serilog.Sinks.NamedPipe.Reader;

/// <summary>
/// Stands in for <see cref="DecoderFallback.ExceptionFallback"/>. It records the invalid bytes instead of throwing, so that the
/// decoder keeps its state and carries on from the right place.
/// </summary>
internal sealed class DecodingErrorRecorder : DecoderFallback
{
    public override int MaxCharCount => 0;


    public override DecoderFallbackBuffer CreateFallbackBuffer()
        => new DecodingErrorRecorderBuffer(this);


    public void Record(byte[] bytesUnknown, int index)
        => _error ??= new DecoderFallbackException("The bytes are not valid in the encoding.", bytesUnknown, index);


    /// <summary>Returns the first error recorded since the last call, or <see langword="null"/> if there is none.</summary>
    public DecoderFallbackException? Take()
    {
        var error = _error;
        _error = null;
        return error;
    }


    private DecoderFallbackException? _error;
}
