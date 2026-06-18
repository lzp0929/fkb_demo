# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A minimal .NET 8 Windows console app that exercises the QtCore/Qira native SDK (`qiracore-sdk-1.5.0.dll`) for FKB (Function Knowledge Base) integration testing. It was extracted from `ImmersiveAiPen/KeyFunction/Qira` into a standalone runnable demo — there is no UI layer, Azure OpenAI fallback, or image-query support that the original `QiraService` had.

Not a git repository — there is no version control in this directory.

## Build & run

```bash
dotnet build
dotnet run -- <command> [args]
```

Must build/run as **x64** (`PlatformTarget` is pinned to x64 in `FkbDemo.csproj`) because `qiracore-sdk-1.5.0.dll` is a native x64 DLL — it cannot run as AnyCPU or x86.

Prerequisites for actually running it (not needed for code edits): .NET 8 SDK x64, Qira background process installed and running, `qiracore-sdk-1.5.0.dll` present in the project root (copied to output dir on build via the `.csproj` `<None Update>` item).

Commands (`Program.cs`):
```
dotnet run -- memory-add-text "text"
dotnet run -- memory-add-image "C:\path\image.jpg" "text"
dotnet run -- memory-restore "content" [summary|caption|topic] [superId] [date]
dotnet run -- memory-get 3,4 [fields]
dotnet run -- document-add-pdf "C:\path\file.pdf"
dotnet run -- document-list [folderPath]
```

No test project exists in this repo.

## Architecture

Call chain, top to bottom:

```
Program.cs                          CLI entry: parse args -> InitializeAsync -> dispatch command -> print result
  -> FkbDemoService (IFkbClient)     business layer — public async API (AddMemoryTextAsync, GetMemoryAsync, etc.)
        -> QtCoreSyncHelper          protocol adapter (sync request/response, and streaming-with-callback)
              -> QtCoreStaticClient  static SDK client wrapper, owns the single native connection
                    -> QuantumCoreClient (private nested class, P/Invoke)
                          -> qiracore-sdk-1.5.0.dll   native layer
        -> BizConcurrentDict         static, process-wide JobId -> TaskCompletionSource / intent maps
```

### Session / connection lifecycle

- `FkbDemoService.InitializeAsync` kicks off a background `ConnectLoopAsync` (guarded by `_connectLoopStarted` so it only starts once) and then polls `_sessionId` until it's populated or the timeout elapses.
- `ConnectLoopAsync` activates Qira via a registry write (`TryActivateQira` — sets `HKCU\Software\Lenovo\Lenovo Qira\MainSetting\UIStatus`), initializes the native SDK, subscribes to `QtCoreStaticClient.QTCoreResultReceivedEvent`, then polls `QtCoreSyncHelper.GetConnectStatus()` every 2s until connected, at which point it calls `CreateSession()` (a *synchronous* SDK call via `QtCoreSyncHelper.SendCommand`, distinct from the streaming path).
- One `FkbDemoService` instance == one Qira session. Repeated calls reuse the same `_sessionId`.

### Two request modes

1. **Sync** (`QtCoreSyncHelper.SendCommand` / `GetSyncResult`) — used only for `CreateSession`. Spin-waits for a `TaskCompletionSource` to appear in `BizConcurrentDict`'s job-task map, with a caller-specified timeout.
2. **Streaming** (`QtCoreSyncHelper.SendCommandStream`) — used for all FKB business calls. Returns immediately with a `jobId`; results arrive asynchronously through the native callback and are matched back to the original C# caller via `_pendingResponses` / `_activeJobId` in `FkbDemoService`, completing a `TaskCompletionSource<string?>` that `SendCommandAndWaitAsync` awaits.

### Native callback path

```
qiracore-sdk native thread -> ResultDelegate(outputDataPtr)
  -> QuantumCoreClient.InternalOnResult           marshal native struct -> (jobId, status, text)
        -> QtCoreStaticClient.OnQTCoreResultReceived
              -> QTCoreResultReceivedEvent.Invoke
                    -> FkbDemoService.OnResultReceived(jobId, status, data)
                          - looks up intent in BizConcurrentDict (150ms retry if not yet registered —
                            the native callback can race ahead of TryAddJobId)
                          - QTCore-module jobs (CreateSession) -> resolve sync TaskCompletionSource
                          - streaming jobs -> parse chunk JSON {"type":"text","response":"..."},
                            append to buffer, fire OnChunk, resolve pendingResponse on completion
```

This callback runs on a thread owned by the native SDK, not on the caller's thread — keep that in mind when touching shared mutable state (`_activeJobId`, `_pendingResponses`, `BizConcurrentDict`) from either side.

### FKB-specific conventions (`Core/QTCoreBase.cs`)

- `QTBrainHandler.Fkb_Memory` ("fkb_memory") is the handler name for memory operations; `QTBrainHandler.Document` ("document") for document operations.
- `FkbOperations` constants (`AddMemory`, `GetMemory`, `RestoreMemory`) are the `action` values sent inside the FKB request body.
- Memory requests always include `model = "lucene_LATC-Srv"`.
- `RestoreMemoryAsync`'s `bucket` parameter must be one of `summary` / `caption` / `topic` (validated by `IsValidMemoryBucket`).
- Code still contains `// TODO-FKB` markers (e.g. unused `QTCoreAPIs` constants, the dead `Send()`/`SendFkb*`/`SendDocument*` private methods) — these are leftover scaffolding from before the FKB wire format was confirmed; the public `IFkbClient` methods on `FkbDemoService` are the ones actually wired up and in use.

### Concurrency notes

- `FkbDemoService._sendLock` (a `SemaphoreSlim(1,1)`) serializes calls to `SendCommandAndWaitAsync` — only one outstanding FKB request at a time per service instance. Starting a new request aborts whatever job was previously active (`_activeJobId`).
- `BizConcurrentDict`'s dictionaries are `static`, so all `FkbDemoService`/`QtCoreSyncHelper` instances in the process share the same JobId space.
