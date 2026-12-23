using static Serilog.Sinks.NamedPipe.Tests.TestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeLoggerConfigurationExtensionsTests
{
    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_WithAZeroTimeLimit_ShouldCancelAsSoonAsTheLoggerIsDisposed(string method)
    {
        var sessionToken = new TaskCompletionSource<CancellationToken>();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            sessionToken.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var name = GeneratePipeName();
        var configuration = new LoggerConfiguration();
        _ = method switch {
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient) => configuration.WriteTo.NamedPipeClient(name, sessionRunner: runner, drainTimeout: TimeSpan.Zero),
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer) => configuration.WriteTo.NamedPipeServer(name, sessionRunner: runner, drainTimeout: TimeSpan.Zero),
            _ => configuration.WriteTo.NamedPipe(WaitForeverAsync, sessionRunner: runner, drainTimeout: TimeSpan.Zero)
        };
        var logger = configuration.CreateLogger();
        var token = await sessionToken.Task.WaitAsync(TestCancellationToken);
        logger.Error("undeliverable");

        var disposing = logger.DisposeAsync();

        //Any other limit would leave the session running until the limit had passed
        Assert.True(token.IsCancellationRequested);
        await disposing;
    }


    [Theory(Timeout = GuardMilliseconds)]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [InlineData(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_ShouldRunSessionsThroughTheSuppliedRunner(string method)
    {
        var called = new TaskCompletionSource();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            called.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var name = GeneratePipeName();
        var configuration = new LoggerConfiguration();
        _ = method switch {
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient) => configuration.WriteTo.NamedPipeClient(name, sessionRunner: runner),
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer) => configuration.WriteTo.NamedPipeServer(name, sessionRunner: runner),
            _ => configuration.WriteTo.NamedPipe(_ => throw new IOException("Unused"), sessionRunner: runner)
        };
        await using var logger = configuration.CreateLogger();

        await called.Task.WaitAsync(TestCancellationToken);
    }
}
