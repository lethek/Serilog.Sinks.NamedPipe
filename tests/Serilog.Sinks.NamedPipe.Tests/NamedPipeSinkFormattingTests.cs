using System.IO.Pipes;

using Serilog.Events;
using Serilog.Formatting;
using Serilog.Formatting.Compact;

using static Serilog.Sinks.NamedPipe.Tests.SinkTestSupport;


namespace Serilog.Sinks.NamedPipe.Tests;

public class NamedPipeSinkFormattingTests
{
    [Fact(Timeout = GuardMilliseconds)]
    public async Task WhenAnEventCannotBeFormatted_ShouldDropAndReportItAndWriteTheNextToTheSamePipe()
    {
        var clock = new ControlledTimeProvider();
        using var pipes = await ConnectedPipes.CreateAsync();
        var calls = 0;
        PipeStreamFactory factory = _ => {
            calls++;
            return new ValueTask<PipeStream>(pipes.SinkEnd);
        };
        await using var sink = new NamedPipeSink(factory, null, new FailingFormatter(), 100, timeProvider: clock);
        var failures = new List<(string Message, Exception Exception)>();
        sink.OnWriteFailure += (_, logEvent, ex) => failures.Add((logEvent.MessageTemplate.Text, ex));

        sink.Emit(CreateEvent("before"));
        sink.Emit(CreateEvent("unformattable"));
        sink.Emit(CreateEvent("after"));

        //Each raw line must be a whole event, with none of the failed event's partial text
        Assert.Equal("before", Render(await pipes.ReadLineAsync()));
        var next = await pipes.ReadLineAsync();
        Assert.DoesNotContain("partial", next);
        Assert.Equal("after", Render(next));
        var failure = Assert.Single(failures);
        Assert.Equal("unformattable", failure.Message);
        Assert.IsType<FormatException>(failure.Exception);
        Assert.Equal(1, calls);
    }


    private sealed class FailingFormatter : ITextFormatter
    {
        public void Format(LogEvent logEvent, TextWriter output)
        {
            if (logEvent.MessageTemplate.Text == "unformattable") {
                output.Write("partial");
                throw new FormatException("Cannot format");
            }
            _inner.Format(logEvent, output);
        }


        private readonly CompactJsonFormatter _inner = new();
    }
}
