# Change Log

---

## Unreleased

---

## 4.0.0 - 2026-12-24

### Breaking Changes

* The sink now waits between failed connection attempts instead of retrying immediately: 100 ms at first, doubling up to 30 seconds, and reset once an event is written.
* `NamedPipe`, `NamedPipeClient` and `NamedPipeServer` have new optional parameters. Existing code still compiles, but assemblies compiled against an earlier version must be recompiled.
* Disposing the sink now sends the queued events before it returns, so it can take up to 2 seconds when they cannot be delivered. Pass a `drainTimeout` of zero for the previous behaviour.
* `OnMessagePumpError` is now also raised when a pipe closes or breaks before any event was written to it.

### Features

* Symbol packages (`.snupkg`) are now published for all three packages.
* The published assemblies now carry the release's assembly and file versions instead of `1.0.0.0`.
* Added the `PipeSessionRunner` delegate, passed as `sessionRunner`, for supplying your own retry policy (such as a Polly `ResiliencePipeline`).
* Added a dependency on `Microsoft.Bcl.TimeProvider` for targets older than .NET 8.
* Added the `drainTimeout` parameter, which limits how long disposing the sink keeps sending queued events. The default is 2 seconds.
* Added `NamedPipeReaderOptions` to Serilog.Sinks.NamedPipe.Reader, with new `NamedPipeAsyncReader` constructor and static method overloads which accept it.
* `NamedPipeReaderOptions.MaxLineLength` limits the decoded characters in a line or message. The default is 1,048,576, and it also applies when no options are given.
* `NamedPipeReaderOptions.OnLineSkipped` is called for each skipped line or message, with the reason (`TooLong`, `NotLogEvent` or `InvalidEncoding`). `NotLogEvent` includes the text and the parsing error.
* Added `NamedPipeAsyncReader.ReadAllLinesAsync` and `ReadAllLogEventsAsync` static overloads which take a connected `PipeStream` and read it until it closes. The caller keeps ownership of the pipe.

### Bug Fixes

* The reader no longer blocks a thread while waiting for data in byte mode, and cancelling an idle read now works.
* The reader no longer holds a line or message of any length in memory. Longer ones than the limit are skipped.
* `ReadAllLogEventsAsync` now skips a line which is not a log event instead of throwing and ending the enumeration.
* The reader no longer ends the enumeration when an encoding which throws on invalid bytes rejects what it read. The line or message is skipped and reported to `OnLineSkipped` with the new `InvalidEncoding` reason.
* A formatter which flushes the `TextWriter` it is given no longer writes part of an event to the pipe. The sink ignores the flush and still sends each event in a single write.
* The reader now decodes a character which the pipe closed partway through, giving the replacement character or an `InvalidEncoding` report, instead of returning the cut-off line as if it were whole.
* Fixed the sink raising `OnQueueSuccess` for an event which a full queue dropped. It now raises `OnQueueFailure`.
* Disposing the sink from one of its own event handlers returns at once, and the queued events are still sent.
* Fixed an exception from an `OnWriteSuccess`, `OnWriteFailure`, `OnPipeBroken` or `OnPipeDisconnected` handler closing a healthy pipe or changing what the sink reports. It is now logged to `SelfLog`.
* Fixed an exception from an `OnMessagePumpError` handler stopping the sink for good.
* An exception from an `OnMessagePumpStopped` handler is now logged to `SelfLog` instead of being lost.
* Fixed the sink retrying in a tight loop while it could not connect.
* Fixed an event that the formatter cannot format blocking every event behind it. It is now dropped and reported through `OnWriteFailure` and `SelfLog`, and none of its partial text is written.
* Fixed an event that the `Encoding` cannot encode being retried forever. It is now dropped and reported in the same way.
* Fixed the sink stopping for good when the `PipeStreamFactory` threw an `OperationCanceledException`, such as for a connect timeout.
* Fixed disposing the sink hanging while a write was stalled because the other end of the pipe was not reading.
* Fixed disposing the sink hanging when a `PipeStreamFactory` or `PipeSessionRunner` ignored its cancellation token or blocked its thread. `DisposeAsync` waits at most one second after the drain time limit for the message pump to stop.
* Fixed disposing the sink losing the events which were still queued.
* The sink's queue no longer declares a single writer, because Serilog may call `Emit` from several threads at once.

---

## 3.0.0

### Breaking Changes

* Updated dependencies: the default Serilog dependency is now v4.0.0.

### Notes

* Removed the .NET Core 3.1 testing target; it may work but no guarantees.

---

## 2.0.1

### Bug Fixes

* Fixed a Serilog.Sinks.NamedPipe.Reader bug where reading logs in Message transmission mode returned an empty string when the pipe's connection breaks.

---

## 2.0.0

### Breaking Changes

* Default pipe direction (when none specified) is now `PipeDirection.InOut` for all factories and sinks.
* Moved factories into the `NamedPipeFactories` class from the new [Serilog.Sinks.NamedPipe.Factories](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe.Factories) package.
  * `NamedPipeSink.CreatePipeStreamFactory<T>` is now `NamedPipeFactories.CreateFactory<T>`.
  * `NamedPipeSink.DefaultClientPipeStreamFactory` is now `NamedPipeFactories.DefaultClientFactory`.
  * `NamedPipeSink.DefaultServerPipeStreamFactory` is now `NamedPipeFactories.DefaultServerFactory`.

### Features

* Added new project for reading log events from a named pipe (particularly one written to by a NamedPipeSink): [Serilog.Sinks.NamedPipe.Reader](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe.Reader).
* Added new project for creating a factory that provides a pipe to read/write log events: [Serilog.Sinks.NamedPipe.Factories](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe.Factories).
* Added additional factories for creating named-pipe factories that use Message transmission mode:
  * `NamedPipeFactories.DefaultMessageClientFactory`
  * `NamedPipeFactories.DefaultMessageServerFactory`
* Added a `pipeTransmissionMode` parameter to the Serilog configuration extension method `NamedPipeClient(...)`

---

## 1.1.0

### Features

* NamedPipeSink is now public so notification events may be subscribed to and custom factory methods called.
* Exposed public static methods for creating PipeStreamFactory instances:
  * `NamedPipeSink.CreatePipeStreamFactory<T>`
  * `NamedPipeSink.DefaultClientPipeStreamFactory`
  * `NamedPipeSink.DefaultServerPipeStreamFactory` 

---

## 1.0.1

### Features

* Specify Serilog v2.8.0 as a minimum dependency rather than v3.0.
* Implemented IAsyncDisposable in NamedPipeSink.  

---

## 1.0.0

### Features
 
* First version
