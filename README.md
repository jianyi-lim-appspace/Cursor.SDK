# Cursor.SDK

A .NET 10 SDK for programmatic control of the [Cursor AI](https://cursor.com) agent. Wraps the Cursor CLI (`cursor-agent`) over stdio NDJSON, mirroring the GitHub Copilot SDK API surface for drop-in compatibility.

## Requirements

- .NET 10
- [Cursor](https://cursor.com) installed, or the `agent` binary available at `~/.local/bin/agent`
- A Cursor API key (`crsr_...`) from [cursor.com/settings](https://cursor.com/settings)

## Installation

```bash
dotnet add package Cursor.SDK
```

## Quick Start

```csharp
await using var client = new CursorClient(new CursorClientOptions
{
    CursorToken = "crsr_...", // or set CURSOR_API_KEY env var
});

await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "composer-2-fast",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

var response = await session.SendAndWaitAsync(new MessageOptions
{
    Prompt = "Explain async/await in C# in one sentence."
});

Console.WriteLine(response?.Data.Content);
```

## Streaming

Subscribe to events with `session.On()` before calling `SendAsync`:

```csharp
using var sub = session.On(evt =>
{
    if (evt is AssistantMessageDeltaEvent delta)
        Console.Write(delta.Data.DeltaContent); // partial chunk

    if (evt is AssistantMessageEvent msg)
        Console.WriteLine(); // final message complete

    if (evt is ToolExecutionStartEvent tool)
        Console.WriteLine($"[tool: {tool.Data.ToolName}]");
});

await session.SendAndWaitAsync(new MessageOptions { Prompt = "List files in /tmp" });
```

## Multi-Turn Conversations

Sessions automatically maintain context across turns — just keep calling `SendAndWaitAsync`:

```csharp
await session.SendAndWaitAsync(new MessageOptions { Prompt = "My name is Alice." });
await session.SendAndWaitAsync(new MessageOptions { Prompt = "What is my name?" });
// → "Your name is Alice."
```

## Resuming a Session

```csharp
// Save the session ID
var sessionId = session.SessionId;

// Later, in a new process:
await using var resumed = await client.ResumeSessionAsync(sessionId, new ResumeSessionConfig
{
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

await resumed.SendAndWaitAsync(new MessageOptions { Prompt = "Continue where we left off." });
```

## Configuration

### CursorClientOptions

| Property | Description | Default |
|---|---|---|
| `CursorToken` | Cursor API key. Also read from `CURSOR_API_KEY` env var. | `null` |
| `CliPath` | Path to the `agent` binary. Also read from `CURSOR_AGENT_PATH` env var. | `~/.local/bin/agent` |
| `Cwd` | Working directory for CLI processes. | `null` |
| `Logger` | `ILogger` for SDK diagnostics. | `NullLogger` |
| `AutoStart` | Validate the CLI automatically on first use. | `true` |

### SessionConfig

| Property | Description |
|---|---|
| `Model` | Model ID (e.g. `"composer-2-fast"`, `"claude-sonnet-4-5"`). |
| `OnPermissionRequest` | **Required.** Use `PermissionHandler.ApproveAll` to skip prompts. |
| `SessionId` | Explicit session ID. Auto-generated UUID if omitted. |

## Event Reference

All events are dispatched through `session.On(Action<object> handler)`. Pattern-match on the type:

| Event | When |
|---|---|
| `AssistantMessageDeltaEvent` | Partial streaming chunk (has `Data.DeltaContent`) |
| `AssistantMessageEvent` | Final complete response (has `Data.Content`) |
| `ToolExecutionStartEvent` | Cursor CLI started a tool call |
| `ToolExecutionCompleteEvent` | Cursor CLI finished a tool call |
| `SessionStartEvent` | Session initialized (has `Data.SessionId`, `Data.SelectedModel`) |
| `SessionIdleEvent` | Turn complete — no more events for this prompt |
| `SessionErrorEvent` | CLI reported an error |
| `AbortEvent` | Generation was aborted via `AbortAsync()` |
| `SessionMcpServersLoadedEvent` | MCP servers connected |

## How It Works

Each `SendAsync` call spawns a short-lived `cursor-agent` process:

```
dotnet app
    └─ CursorSession.SendAsync()
           └─ cursor-agent --output-format stream-json --trust --resume <id> --force --stream-partial-output <prompt>
                  stdout → NDJSON events → SessionEvents dispatched to On() handlers
```

- **Session continuity**: `--resume <sessionId>` is passed on every turn. The CLI creates a fresh session if the ID is unknown, or resumes the existing one.
- **Tool execution**: The Cursor CLI executes all tools internally (bash, file editing, web search, etc.). `ToolExecutionStartEvent` / `ToolExecutionCompleteEvent` let you observe what the agent is doing.
- **Streaming**: `--stream-partial-output` causes partial assistant messages (with `timestamp_ms`) to be emitted during generation, translated to `AssistantMessageDeltaEvent`.

## API Surface

```
CursorClient
├── StartAsync()
├── StopAsync() / ForceStopAsync()
├── GetAuthStatusAsync()     → GetAuthStatusResponse
├── ListModelsAsync()        → List<ModelInfo>
├── CreateSessionAsync()     → CursorSession
├── ResumeSessionAsync()     → CursorSession
├── ListSessionsAsync()      → List<SessionMetadata>
├── DeleteSessionAsync()
└── GetQuotaAsync()

CursorSession
├── On(Action<object>)       → IDisposable
├── SendAsync()              → string (messageId)
├── SendAndWaitAsync()       → AssistantMessageEvent?
├── GetMessagesAsync()       → IReadOnlyList<SessionEvent>
└── AbortAsync()
```

## License

MIT
