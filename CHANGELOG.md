# Change Log

---

## Unreleased

### Features

* Added `NamedPipeReaderOptions` to Serilog.Sinks.NamedPipe.Reader, with new `NamedPipeAsyncReader` constructor and static method overloads which accept it.
* `NamedPipeReaderOptions.MaxLineLength` limits the decoded characters in a line or message. The default is 1,048,576, and it also applies when no options are given.
* `NamedPipeReaderOptions.OnLineSkipped` is called for each skipped line or message, with the reason (`TooLong` or `NotLogEvent`). `NotLogEvent` includes the text and the parsing error.
* Added `NamedPipeAsyncReader.ReadAllLinesAsync` and `ReadAllLogEventsAsync` static overloads which take a connected `PipeStream` and read it until it closes. The caller keeps ownership of the pipe.

### Bug Fixes

* The reader no longer blocks a thread while waiting for data in byte mode, and cancelling an idle read now works.
* The reader no longer holds a line or message of any length in memory. Longer ones than the limit are skipped.
* `ReadAllLogEventsAsync` now skips a line which is not a log event instead of throwing and ending the enumeration.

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
