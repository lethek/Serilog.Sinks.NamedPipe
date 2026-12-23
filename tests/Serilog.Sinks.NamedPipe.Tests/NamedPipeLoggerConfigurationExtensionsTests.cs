using static Serilog.Sinks.NamedPipe.Tests.TestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

[NotInParallel(nameof(NamedPipeLoggerConfigurationExtensionsTests))]
public class NamedPipeLoggerConfigurationExtensionsTests
{
    [Test, Timeout(GuardMilliseconds)]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_WithAZeroTimeLimit_ShouldCancelAsSoonAsTheLoggerIsDisposed(string method)
    {
        var sessionToken = new TaskCompletionSource<CancellationToken>();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            sessionToken.TrySetResult(cancellationToken);
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        var logger = Configure(method, runner, TimeSpan.Zero).CreateLogger();
        var token = await sessionToken.Task.WaitAsync(TestCancellationToken);
        logger.Error("undeliverable");

        var disposing = logger.DisposeAsync();

        //Any other limit would leave the session running until the limit had passed
        await Assert.That(token.IsCancellationRequested).IsTrue();
        await disposing;
    }


    [Test, Timeout(GuardMilliseconds)]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipe))]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient))]
    [Arguments(nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer))]
    public async Task Configuration_ShouldRunSessionsThroughTheSuppliedRunner(string method)
    {
        var called = new TaskCompletionSource();
        PipeSessionRunner runner = async (_, cancellationToken) => {
            called.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
        };
        await using var logger = Configure(method, runner).CreateLogger();

        await called.Task.WaitAsync(TestCancellationToken);
    }


    //The runner never calls the session, so no pipe is ever opened
    private static LoggerConfiguration Configure(string method, PipeSessionRunner runner, TimeSpan? drainTimeout = null)
    {
        var name = GeneratePipeName();
        var writeTo = new LoggerConfiguration().WriteTo;
        return method switch {
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeClient) => writeTo.NamedPipeClient(name, sessionRunner: runner, drainTimeout: drainTimeout),
            nameof(NamedPipeLoggerConfigurationExtensions.NamedPipeServer) => writeTo.NamedPipeServer(name, sessionRunner: runner, drainTimeout: drainTimeout),
            _ => writeTo.NamedPipe(WaitForeverAsync, sessionRunner: runner, drainTimeout: drainTimeout)
        };
    }
}
