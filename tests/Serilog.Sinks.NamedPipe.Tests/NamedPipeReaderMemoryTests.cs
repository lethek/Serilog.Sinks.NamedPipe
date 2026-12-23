using System.IO.Pipes;
using System.Text;

using Serilog.Sinks.NamedPipe.Reader;


namespace Serilog.Sinks.NamedPipe.Tests;

//Measures the whole process's heap, so nothing else may run at the same time
[CollectionDefinition(nameof(NamedPipeReaderMemoryTests), DisableParallelization = true)]
[Collection(nameof(NamedPipeReaderMemoryTests))]
public class NamedPipeReaderMemoryTests
{
    [Fact(Timeout = 60_000)]
    public async Task ReadAllLines_WithALineFarOverTheLimit_ShouldNotRetainItAndShouldReadTheNextLine()
    {
        var token = TestContext.Current.CancellationToken;
        var pipeName = @$"Serilog.Sinks.NamedPipe.Tests\{Guid.NewGuid()}";
        await using var peer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: token)
            .GetAsyncEnumerator(token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(token);

        var chunk = Encoding.UTF8.GetBytes(new string('x', 64 * 1024));
        var before = GC.GetTotalMemory(forceFullCollection: true);

        //32M characters, which is 64 MB if the reader holds on to them
        for (var i = 0; i < 512; i++) {
            await peer.WriteAsync(chunk, token);
        }

        //The writes only finish once the reader has taken all but the last few buffers' worth, and the line has not ended yet
        var retained = GC.GetTotalMemory(forceFullCollection: true) - before;

        await peer.WriteAsync("\nnext\n"u8.ToArray(), token);

        Assert.True(await next);
        Assert.InRange(retained, long.MinValue, 16 * 1024 * 1024);
        Assert.Equal("next", lines.Current);
    }
}
