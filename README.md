# Cursor.SDK

A .NET 10 SDK for programmatic control of the [Cursor AI](https://cursor.com) agent. Communicates via the **Agent Client Protocol (ACP)** — a JSON-RPC 2.0 standard — over a single long-lived process. Custom tools are bridged automatically through an in-process MCP server.

> **Note:** This SDK is in preview and may change in breaking ways.

## Requirements

- .NET 10
- [Cursor](https://cursor.com) installed, or the `agent` binary available at `~/.local/bin/agent`
- A Cursor API key (`crsr_...`) from [cursor.com/settings](https://cursor.com/settings), or an existing `agent login`

## Installation

```bash
dotnet add package Cursor.SDK
```

## Quick Start

```csharp
using Cursor.SDK;

await using var client = new CursorClient(new CursorClientOptions
{
    CursorToken = "crsr_...", // or set CURSOR_API_KEY env var
});
await client.StartAsync();

await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-6",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

session.On(evt =>
{
    if (evt is AssistantMessageDeltaEvent delta)
        Console.Write(delta.Data.DeltaContent);
    else if (evt is SessionIdleEvent)
        Console.WriteLine();
});

await session.SendAndWaitAsync(new MessageOptions { Prompt = "What is 2+2?" });
```

Or use `SendAndWaitAsync` for a simpler one-shot pattern:

```csharp
var response = await session.SendAndWaitAsync(new MessageOptions
{
    Prompt = "Explain async/await in C# in one sentence."
});
Console.WriteLine(response?.Data.Content);
```

## How It Works

The SDK communicates with the Cursor CLI via the **Agent Client Protocol (ACP)**, a bidirectional JSON-RPC 2.0 standard designed for AI coding agents.

```
dotnet app
    └─ CursorClient.StartAsync()
           └─ agent acp          (single long-lived process)
                  ├─ stdin  ← JSON-RPC requests  (session/new, session/prompt, ...)
                  └─ stdout → JSON-RPC responses + notifications (session/update, ...)
```

- **Single process:** One `agent acp` process is shared across all sessions (not per-turn).
- **Bidirectional:** The agent can call back to the SDK for permissions, file access, and terminal operations.
- **Session continuity:** Sessions persist to disk and can be resumed across process restarts via `session/load`.
- **Custom tools:** `AIFunction` tools are exposed via an in-process HTTP MCP server — no separate process or installation required.

## Custom Tools

Expose your own C# functions to the agent. The SDK automatically starts an in-process MCP server and registers it with the Cursor CLI — zero configuration needed.

```csharp
using System.ComponentModel;
using Microsoft.Extensions.AI;

[Description("Get the current weather for a city")]
static string GetWeather([Description("City name")] string city)
    => $"72°F and sunny in {city}";

[Description("Look up a JIRA issue by ID")]
static async Task<string> LookupIssue([Description("Issue ID")] string id)
{
    var issue = await jiraClient.GetIssueAsync(id);
    return $"{issue.Key}: {issue.Summary} ({issue.Status})";
}

await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-6",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    Tools =
    [
        AIFunctionFactory.Create(GetWeather),
        AIFunctionFactory.Create(LookupIssue),
    ],
});
```

When the agent calls `GetWeather`, the SDK:
1. Receives the tool call via the in-process HTTP MCP server
2. Executes your C# function directly (no IPC, no separate process)
3. Returns the result to the agent
4. Emits `ToolExecutionStartEvent` and `ToolExecutionCompleteEvent` with the real tool name and result

## Streaming

Streaming is enabled by default. Response chunks arrive as `AssistantMessageDeltaEvent`:

```csharp
session.On(evt =>
{
    switch (evt)
    {
        case AssistantMessageDeltaEvent delta:
            Console.Write(delta.Data.DeltaContent);
            break;
        case AssistantMessageEvent msg:
            Console.WriteLine($"\n[Complete: {msg.Data.Content.Length} chars]");
            break;
        case SessionIdleEvent:
            Console.WriteLine("[Turn complete]");
            break;
    }
});

await session.SendAsync(new MessageOptions { Prompt = "Tell me a short story" });
```

## Multi-Turn Conversations

Sessions maintain context across turns:

```csharp
await session.SendAndWaitAsync(new MessageOptions { Prompt = "My name is Alice." });
var response = await session.SendAndWaitAsync(new MessageOptions { Prompt = "What is my name?" });
Console.WriteLine(response?.Data.Content); // "Your name is Alice."
```

## Resuming Sessions

Sessions persist to disk and can be resumed in a new process:

```csharp
var sessionId = session.SessionId; // save this

// Later, in a new process:
await using var resumed = await client.ResumeSessionAsync(sessionId, new ResumeSessionConfig
{
    OnPermissionRequest = PermissionHandler.ApproveAll,
});
var response = await resumed.SendAndWaitAsync(new MessageOptions { Prompt = "Continue where we left off." });
```

## MCP Servers

Connect external MCP servers to extend the agent's capabilities:

```csharp
await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-6",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    McpServers = new Dictionary<string, object>
    {
        ["my-tools"] = new McpLocalServerConfig
        {
            Command = "node",
            Args = ["./mcp-server.js"],
            Env = new Dictionary<string, string> { ["API_KEY"] = "..." },
        },
        ["remote"] = new McpRemoteServerConfig
        {
            Url = "https://my-mcp-server.example.com",
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ..." },
        },
    },
});
```

MCP servers are passed to the Cursor CLI inline via ACP `session/new` — no config files are modified.

## Event Types

Sessions emit events through `session.On()`. Use pattern matching:

```csharp
session.On(evt =>
{
    switch (evt)
    {
        case AssistantMessageDeltaEvent delta:
            Console.Write(delta.Data.DeltaContent);
            break;
        case AssistantMessageEvent msg:
            Console.WriteLine(msg.Data.Content);
            break;
        case ToolExecutionStartEvent tool:
            Console.WriteLine($"Tool: {tool.Data.ToolName} ({tool.Data.Kind})");
            break;
        case ToolExecutionCompleteEvent done:
            Console.WriteLine($"Result: {done.Data.Result?.Content}");
            break;
        case SessionIdleEvent:
            Console.WriteLine("Turn complete.");
            break;
        case SessionErrorEvent err:
            Console.WriteLine($"Error [{err.Data.ErrorType}]: {err.Data.Message}");
            break;
    }
});
```

### Event Reference

| Event | Type Constant | Key Data Fields |
|---|---|---|
| `AssistantMessageDeltaEvent` | `assistant.message_delta` | `DeltaContent` |
| `AssistantMessageEvent` | `assistant.message` | `Content`, `MessageId` |
| `ToolExecutionStartEvent` | `tool.execution_start` | `ToolCallId`, `ToolName`, `Kind`, `Arguments`, `McpServerName` |
| `ToolExecutionCompleteEvent` | `tool.execution_complete` | `ToolCallId`, `Success`, `Result` (Content/DetailedContent), `Error` (Message/Code) |
| `SessionStartEvent` | `session.start` | `SessionId`, `SelectedModel` |
| `SessionIdleEvent` | `session.idle` | (turn complete) |
| `SessionErrorEvent` | `session.error` | `ErrorType`, `Message` |
| `UserMessageEvent` | `user.message` | `Content` |
| `AbortEvent` | `abort` | `Reason` |

### Copilot SDK Compatibility

The event types match the GitHub Copilot SDK contract. `ToolExecutionCompleteData` includes:
- `Success` (bool) — matches Copilot's `success` field
- `Result` (`ToolExecutionCompleteResult`) — serialized identically via `SafeSerialize`
- `Error` (`ToolExecutionCompleteError`) — with `Message` and `Code`
- `ToolTelemetry`, `Model`, `InteractionId`, `ParentToolCallId` — all present for compatibility

## Permission Handling

`OnPermissionRequest` is **required** on every session. The agent calls it before executing tools.

```csharp
// Approve everything (for testing/automation)
OnPermissionRequest = PermissionHandler.ApproveAll,

// Custom logic
OnPermissionRequest = async (request, invocation) =>
{
    if (request.Kind == "shell")
        return new PermissionRequestResult { Kind = PermissionRequestResultKind.DeniedInteractivelyByUser };

    return new PermissionRequestResult { Kind = PermissionRequestResultKind.Approved };
},
```

With ACP, permissions flow via `session/request_permission` — the agent asks the SDK, and the SDK responds with the user's decision.

## API Surface

```
CursorClient
├── StartAsync()                  — start ACP connection (agent acp process)
├── StopAsync() / ForceStopAsync()
├── GetAuthStatusAsync()          → GetAuthStatusResponse
├── ListModelsAsync()             → List<ModelInfo>
├── CreateSessionAsync()          → CursorSession
├── ResumeSessionAsync()          → CursorSession
├── ListSessionsAsync()           → List<SessionMetadata>
├── GetSessionMetadataAsync()     → SessionMetadata?
└── DeleteSessionAsync()

CursorSession
├── SessionId                     (string)
├── On(Action<object>)            → IDisposable
├── SendAsync()                   → string (messageId)
├── SendAndWaitAsync()            → AssistantMessageEvent?
├── GetMessagesAsync()            → IReadOnlyList<SessionEvent>
├── AbortAsync()                  → sends session/cancel
└── DisposeAsync()
```

## Architecture

```
┌─────────────────────────────────────────────────┐
│                  Your .NET App                   │
│                                                  │
│  CursorClient ──────────── CursorSession(s)      │
│       │                         │                │
│  AcpConnection              InProcessMcpServer   │
│  (JSON-RPC 2.0)            (HTTP on localhost)   │
└───────┬─────────────────────────┬───────────────┘
        │ stdio                   │ HTTP
        ▼                         ▼
┌───────────────────────────────────────────────┐
│              agent acp (single process)         │
│  ├── session/new, session/prompt               │
│  ├── session/update notifications (streaming)  │
│  ├── session/request_permission (permissions)  │
│  └── MCP tool calls (via HTTP to SDK)          │
└───────────────────────────────────────────────┘
```

## License

MIT
