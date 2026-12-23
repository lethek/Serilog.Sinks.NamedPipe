# Serilog.Sinks.NamedPipe.Reader

[![NuGet](https://img.shields.io/nuget/v/Serilog.Sinks.NamedPipe.Reader.svg)](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe.Reader)
[![Build](https://github.com/lethek/Serilog.Sinks.NamedPipe/actions/workflows/dotnet.yml/badge.svg)](https://github.com/lethek/Serilog.Sinks.NamedPipe/actions/workflows/dotnet.yml)
[![License](https://img.shields.io/github/license/lethek/Serilog.Sinks.NamedPipe)](https://github.com/lethek/Serilog.Sinks.NamedPipe/blob/master/LICENSE)

Provides functionality for reading Serilog log events asynchronously from a named pipe.

It's expected that these events would be written by the [Serilog.Sinks.NamedPipe](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe) Serilog sink but that doesn't necessarily need to be the case.

# Getting started

## Install the [package from NuGet](https://www.nuget.org/packages/Serilog.Sinks.NamedPipe.Reader):

```
dotnet add package Serilog.Sinks.NamedPipe.Reader
```

## Usage

```csharp
// First you need a factory that provides a pipe to read from
var getPipeConnection = NamedPipeFactories.DefaultClientFactory("pipeName");

// Then create a NamedPipeAsyncReader for reading log events from the pipe
var reader = new NamedPipeAsyncReader(getPipeConnection);

// Asynchronously read log events from the pipe. It will automatically try to reconnect if the pipe is broken, until you cancel the cancellationToken.
await foreach (var msg in reader.ReadAllLogEventsAsync(cancellationToken)) {
    Console.WriteLine($"Received log: {msg.RenderMessage()}");
}
```

## Reading a single connected pipe

If you accept connections yourself, the static `ReadAllLogEventsAsync` and `ReadAllLinesAsync` methods also take a connected `PipeStream`. They read until the pipe closes and do not reconnect. You keep ownership of the pipe, so dispose of it yourself. On Windows, create the pipe with `PipeOptions.Asynchronous` so that reads can be cancelled.

```csharp
await foreach (var logEvent in NamedPipeAsyncReader.ReadAllLogEventsAsync(pipe, cancellationToken: cancellationToken)) {
    Console.WriteLine($"Received log: {logEvent.RenderMessage()}");
}
```

## Options

`NamedPipeReaderOptions` can be passed to the constructor and to the static methods. The encoding argument is then required, and `null` means UTF-8 without BOM.

* `MaxLineLength` is the longest line or message accepted, counted in decoded characters. The default is 1,048,576, and it applies even when no options are passed. Longer ones are skipped.
* `OnLineSkipped` is called for each skipped line or message with the reason: `TooLong`, `NotLogEvent` or `InvalidEncoding`. `NotLogEvent` includes the text and the parsing error. An exception thrown by the callback reaches the caller of the enumeration.
* `InvalidEncoding` is only reported when the encoding throws on invalid bytes, such as `new UTF8Encoding(false, true)`. The default encoding replaces them instead. In byte mode the reader cannot tell which line the invalid bytes were in, so it may also skip valid lines that arrived in the same read.

```csharp
var options = new NamedPipeReaderOptions {
    MaxLineLength = 64 * 1024,
    OnLineSkipped = skipped => Console.WriteLine($"Skipped a line: {skipped.Reason}")
};
var reader = new NamedPipeAsyncReader(getPipeConnection, null, options);
```

## License

This library is licensed under the [MIT License](https://opensource.org/licenses/MIT).
