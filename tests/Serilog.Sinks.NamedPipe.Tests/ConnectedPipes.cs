using System.IO.Pipes;

using static Serilog.Sinks.NamedPipe.Tests.TestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

/// <summary>Two ends of a connected named pipe: the one given to the sink, and the peer that the test controls.</summary>
internal sealed class ConnectedPipes : IDisposable
{
    public static async Task<ConnectedPipes> CreateAsync()
    {
        var name = GeneratePipeName();
        var peer = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var sinkEnd = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        var accept = peer.WaitForConnectionAsync(TestCancellationToken);
        await sinkEnd.ConnectAsync(TestCancellationToken);
        await accept;
        return new ConnectedPipes(peer, sinkEnd);
    }


    /// <summary>A factory for connections that the peer has already closed, so that the first write fails.</summary>
    public static async ValueTask<PipeStream> DroppedByPeerAsync(CancellationToken cancellationToken)
    {
        var pipes = await CreateAsync();
        pipes.Peer.Dispose();
        return pipes.SinkEnd;
    }


    public NamedPipeServerStream Peer { get; }
    public PipeStream SinkEnd { get; }


    public async Task<string> ReadLineAsync()
        => await _reader.ReadLineAsync(TestCancellationToken) ?? throw new EndOfStreamException();


    public async Task<string> ReadEventAsync()
        => Render(await ReadLineAsync());


    public void Dispose()
    {
        Peer.Dispose();
        SinkEnd.Dispose();
    }


    private ConnectedPipes(NamedPipeServerStream peer, PipeStream sinkEnd)
    {
        Peer = peer;
        SinkEnd = sinkEnd;
        _reader = new StreamReader(peer);
    }


    private readonly StreamReader _reader;
}
