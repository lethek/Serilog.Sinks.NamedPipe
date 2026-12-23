# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Commands

```sh
dotnet restore --locked-mode
dotnet build -c Debug
dotnet test -c Debug

# One test, or one class. Add `-f net10.0 --project tests/Serilog.Sinks.NamedPipe.Tests` for a single framework.
dotnet test -c Debug --treenode-filter '/*/*/*/NamedPipeServer_WhenNamedPipeIsBroken_ShouldReconnect'
dotnet test -c Debug --treenode-filter '/*/*/NamedPipeAsyncReaderTests/*'
```

- `global.json` selects Microsoft Testing Platform, and the tests use TUnit, so filter with `--treenode-filter` (`/assembly/namespace/class/test`). VSTest's `--filter` does not apply.
- CI restores in locked mode. After changing a package, run `dotnet restore` and commit the updated `packages.lock.json` files.
- CI builds, tests and packs on every push to `main`, and pushes the packages to nuget.org with Trusted Publishing if the `NUGET_USER` secret is set. Pull requests run the same build and tests without publishing.

## Architecture

The solution has three NuGet packages. The sink and the reader do not reference each other. Both reference Factories, which holds the `PipeStreamFactory` delegate: an async function that returns a connected `PipeStream`. The caller controls how a pipe is created and secured, whether it is a client or server, and its transmission mode. Each package has its own `README-*.md`.

### Sink

`Emit` queues events in a channel, and one background pump (`NamedPipeSink.StartAsyncMessagePump`) writes them.

- **Queue.** When it is bounded and full, new events are dropped and `OnQueueFailure` is raised. An event is peeked, written, then dequeued, so a failed write is retried on the next connection. An event that cannot be formatted or encoded is dropped instead.
- **Sessions.** A session connects through the factory and writes until the pipe breaks. The pump runs sessions through a `PipeSessionRunner`, which a caller can replace with their own retry policy. The XML docs on that delegate define how a session may end.
- **Backoff.** The sink adds its own wait after any run in which no event was written. It resets when an event is written, not when a pipe connects.
- **Disposal.** The queue is drained for up to `drainTimeout`, then the pump is cancelled. The caller's factory and runner may block or ignore cancellation, so disposal must never depend on them returning.
- **One write per event.** `FormatterBuffer` gathers the formatter's output, because in message mode each write is a separate message.

### Reader

`NamedPipeAsyncReader` reads either from a factory, calling it again each time a pipe closes, or from one connected `PipeStream` that the caller owns. The other end of the pipe is not trusted: length is limited while decoding, and bad input is skipped and reported to `OnLineSkipped`. `LineSplitter` handles byte mode. Message mode has a separate loop. Both yield `null` internally for a line that is too long.

### Target frameworks

The libraries target .NET Standard 2.0 upwards and the tests only run on .NET 8 and 10. Code under `#if` for older targets is compiled but never tested.

## Conventions

- Every type goes in its own file. Generic and non-generic forms of the same delegate share one.
- Tests go in a class and file named after the class under test plus `Tests`, such as `NamedPipeSinkTests`. Group related tests with `#region`.
- Tests must not rely on real time unless there is no way around it. A real timeout is only a guard that fails a hung test. The sink takes a `TimeProvider` through its internal constructor, and tests pass `ControlledTimeProvider`.
- TUnit runs tests in parallel. Each test class has `[NotInParallel]`, keyed by its own name so its tests run one at a time. The reader tests have no key because they must run alone. Await every `Assert.That` and `Assert....Async` call.
- Tests use real named pipes. Message mode only works on Windows, so mark those tests `[RunOn(OS.Windows)]`. In CI they run in the Windows job and are skipped in the Ubuntu one.
- Record user-visible changes in `CHANGELOG.md` under `## Unreleased`.

## Agent skills

### Issue tracker

Issues are tracked in the Plane project `SSNP` (identifiers like `SSNP-1`). See `docs/agents/issue-tracker.md`.

### Triage labels

Default label names, with categories mapped to Plane work item types. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context. See `docs/agents/domain.md`.
