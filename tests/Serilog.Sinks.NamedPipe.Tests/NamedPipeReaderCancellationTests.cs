using System.IO.Pipes;

using Serilog.Sinks.NamedPipe.Reader;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeReaderCancellationTests
{
    [Fact(Timeout = HungTestTimeout)]
    public async Task ReadAllLines_WhenCancellingAnIdleRead_ShouldNotHaveHeldTheCallingThread()
    {
        var token = TestContext.Current.CancellationToken;
        var pipeName = @$"Serilog.Sinks.NamedPipe.Tests\{Guid.NewGuid()}";
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await using var peer = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        //Not disposed here: if the read blocks, disposing the busy enumerator would hide the failure
        var lines = NamedPipeAsyncReader
            .ReadAllLinesAsync(NamedPipeFactories.DefaultClientFactory(pipeName), cancellationToken: cancellation.Token)
            .GetAsyncEnumerator(token);

        var next = lines.MoveNextAsync();
        await peer.WaitForConnectionAsync(token);
        await peer.WriteAsync("first\n"u8.ToArray(), token);
        Assert.True(await next);

        //The peer is now idle. Requested on another thread so that a blocking read fails the test instead of hanging it
        var request = Task.Factory.StartNew(() => lines.MoveNextAsync().AsTask(), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var pending = await request.WaitAsync(TimeSpan.FromMilliseconds(BlockedReadGuard), token);
        Assert.False(pending.IsCompleted);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await lines.DisposeAsync();
    }


    //Only guards which fail a hung test; no test depends on how long anything takes
    private const int HungTestTimeout = 30_000;
    private const int BlockedReadGuard = 10_000;
}
