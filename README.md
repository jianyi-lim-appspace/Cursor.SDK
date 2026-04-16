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
| **Messaging** | | |
| `AssistantMessageDeltaEvent` | `assistant.message_delta` | `DeltaContent` |
| `AssistantMessageEvent` | `assistant.message` | `Content` |
| `UserMessageEvent` | `user.message` | `Content` |
| **Tool Execution** | | |
| `ToolExecutionStartEvent` | `tool.execution_start` | `ToolCallId`, `ToolName`, `Kind`, `Arguments`, `McpServerName` |
| `ToolExecutionCompleteEvent` | `tool.execution_complete` | `ToolCallId`, `Success`, `Result`, `Error` |
| **Session Lifecycle** | | |
| `SessionStartEvent` | `session.start` | `SessionId`, `SelectedModel` |
| `SessionIdleEvent` | `session.idle` | (turn complete) |
| `SessionErrorEvent` | `session.error` | `ErrorType`, `Message` |
| `AbortEvent` | `abort` | `Reason` |
| **Session State** | | |
| `SessionPlanChangedEvent` | `session.plan_changed` | `Operation`, `Content`, `Title` |
| `SessionModeChangedEvent` | `session.mode_changed` | `PreviousMode`, `NewMode`, `ModeName` |
| `ConfigOptionUpdateEvent` | `config.option_update` | `ConfigId`, `Value`, `Name` |
| `CommandsChangedEvent` | `commands.changed` | `Commands[]` (Name, Description) |
| `SessionInfoEvent` | `session.info` | `InfoType`, `Message`, `Url` |
| `SessionTitleChangedEvent` | `session.title_changed` | `Title` |
| `SessionWarningEvent` | `session.warning` | `WarningType`, `Message`, `Url` |
| `CapabilitiesChangedEvent` | `capabilities.changed` | `Ui` (Elicitation) |
| **Usage & Metrics** | | |
| `AssistantUsageEvent` | `assistant.usage` | `Model`, `InputTokens`, `OutputTokens`, `Cost`, `Duration`, `TtftMs` |
| `SessionUsageInfoEvent` | `session.usage_info` | `TokenLimit`, `CurrentTokens`, `MessagesLength`, `ToolDefinitionsTokens`, `IsInitial` |
| `SessionCompactionStartEvent` | `session.compaction_start` | `SystemTokens`, `ConversationTokens`, `ToolDefinitionsTokens` |
| `SessionCompactionCompleteEvent` | `session.compaction_complete` | `Success`, `PreCompactionTokens`, `PostCompactionTokens`, `CompactionTokensUsed` |
| **MCP** | | |
| `SessionMcpServersLoadedEvent` | `session.mcp_servers_loaded` | `Servers` |
| `SessionMcpServerStatusChangedEvent` | `session.mcp_server_status_changed` | `ServerName`, `Status`, `Error` |

### Copilot SDK Compatibility

The event types match the GitHub Copilot SDK contract. `ToolExecutionCompleteData` includes:
- `Success` (bool) — matches Copilot's `success` field
- `Result` (`ToolExecutionCompleteResult`) — serialized identically via `SafeSerialize`
- `Error` (`ToolExecutionCompleteError`) — with `Message` and `Code`
- `ToolTelemetry`, `Model`, `InteractionId`, `ParentToolCallId` — all present for compatibility

## Usage Tracking

Monitor per-API-call token usage, costs, and latency in real time:

```csharp
session.On(evt =>
{
    if (evt is AssistantUsageEvent usage)
    {
        Console.WriteLine($"Model: {usage.Data.Model}");
        Console.WriteLine($"Tokens: {usage.Data.InputTokens} in / {usage.Data.OutputTokens} out");
        Console.WriteLine($"Cache: {usage.Data.CacheReadTokens} read / {usage.Data.CacheWriteTokens} write");
        Console.WriteLine($"Cost: {usage.Data.Cost} | Duration: {usage.Data.Duration}ms");
        Console.WriteLine($"TTFT: {usage.Data.TtftMs}ms");
    }

    if (evt is SessionUsageInfoEvent info)
    {
        Console.WriteLine($"Context: {info.Data.CurrentTokens}/{info.Data.TokenLimit} tokens");
        Console.WriteLine($"Messages: {info.Data.MessagesLength}");
    }
});
```

Query cumulative session metrics on demand:

```csharp
#pragma warning disable CSDK001 // Experimental API
var metrics = await session.GetUsageMetricsAsync();
Console.WriteLine($"Total requests: {metrics.TotalUserRequests}");
Console.WriteLine($"Total cost: {metrics.TotalPremiumRequestCost}");
Console.WriteLine($"Total API time: {metrics.TotalApiDurationMs}");
Console.WriteLine($"Code changes: +{metrics.CodeChanges.LinesAdded} / -{metrics.CodeChanges.LinesRemoved}");

foreach (var (model, m) in metrics.ModelMetrics)
{
    Console.WriteLine($"  {model}: {m.Requests.Count} requests, {m.Usage.InputTokens} in / {m.Usage.OutputTokens} out");
}
#pragma warning restore CSDK001
```

## Session State Events

Track plan changes, mode switches, config updates, and available commands:

```csharp
session.On(evt =>
{
    switch (evt)
    {
        case SessionPlanChangedEvent plan:
            Console.WriteLine($"Plan [{plan.Data.Operation}]: {plan.Data.Title}");
            if (plan.Data.Content is not null)
                Console.WriteLine(plan.Data.Content);
            break;

        case SessionModeChangedEvent mode:
            Console.WriteLine($"Mode: {mode.Data.PreviousMode} → {mode.Data.NewMode}");
            break;

        case ConfigOptionUpdateEvent config:
            Console.WriteLine($"Config [{config.Data.ConfigId}]: {config.Data.Value}");
            break;

        case CommandsChangedEvent cmds:
            Console.WriteLine($"Available commands: {string.Join(", ", cmds.Data.Commands.Select(c => c.Name))}");
            break;

        case SessionTitleChangedEvent title:
            Console.WriteLine($"Title: {title.Data.Title}");
            break;

        case SessionWarningEvent warning:
            Console.WriteLine($"Warning [{warning.Data.WarningType}]: {warning.Data.Message}");
            break;

        case SessionInfoEvent info:
            Console.WriteLine($"Info [{info.Data.InfoType}]: {info.Data.Message}");
            break;
    }
});
```

## Switching Models and Modes

Change the model or execution mode mid-session:

```csharp
// Switch model — takes effect on the next message
await session.SetModelAsync("claude-sonnet-4-6");
await session.SetModelAsync("gpt-4o");

// Switch mode
await session.SetModeAsync("plan");  // read-only planning mode
await session.SetModeAsync("ask");   // Q&A mode
await session.SetModeAsync("normal"); // back to normal
```

## System Message and Infinite Sessions

Customize the system prompt and enable auto-compaction at session creation:

```csharp
await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-6",
    OnPermissionRequest = PermissionHandler.ApproveAll,

    // Append custom instructions to the default system message
    SystemMessage = new SystemMessageConfig
    {
        Mode = SystemMessageMode.Append,
        Content = "Always respond in bullet points. Prefer concise answers.",
    },

    // Enable infinite sessions with custom thresholds
    InfiniteSessions = new InfiniteSessionConfig
    {
        Enabled = true,
        BackgroundCompactionThreshold = 0.7,  // compact at 70% context usage
        BufferExhaustionThreshold = 0.9,      // hard limit at 90%
    },
});
```

## Elicitation and User Input

Handle structured user input requests from the agent. The SDK dispatches to your handlers when the agent needs clarification:

```csharp
await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-6",
    OnPermissionRequest = PermissionHandler.ApproveAll,

    // Handle structured form dialogs (confirm, select, free-form input)
    OnElicitationRequest = async context =>
    {
        Console.WriteLine($"Agent asks: {context.Message}");
        // Return user's response
        return new ElicitationResult
        {
            Action = SessionUiElicitationResultAction.Accept,
            Content = new Dictionary<string, object> { ["confirmed"] = true },
        };
    },

    // Handle simple text questions (ask_user tool)
    OnUserInputRequest = async (request, invocation) =>
    {
        Console.WriteLine($"Question: {request.Question}");
        Console.Write("> ");
        var answer = Console.ReadLine();
        return new UserInputResponse { Answer = answer };
    },
});
```

Check host capabilities before relying on elicitation:

```csharp
if (session.Capabilities.Ui?.Elicitation == true)
{
    // Agent supports interactive dialogs
}
```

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
├── Capabilities                  (SessionCapabilities — Ui.Elicitation, etc.)
├── On(Action<object>)            → IDisposable
├── SendAsync()                   → string (messageId)
├── SendAndWaitAsync()            → AssistantMessageEvent?
├── SetModelAsync(model)          → switch model mid-session
├── SetModeAsync(mode)            → switch mode (normal/plan/ask)
├── GetMessagesAsync()            → IReadOnlyList<SessionEvent>
├── GetUsageMetricsAsync()        → UsageGetMetricsResult (experimental)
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
┌───────────────────────────────────────────────────┐
│               agent acp (single process)          │
│  ├── session/new, session/prompt, session/cancel  │
│  ├── session/usage/getMetrics (usage RPC)         │
│  ├── session/update notifications:                │
│  │     agent_message_chunk, tool_call,            │
│  │     plan, current_mode_update,                 │
│  │     config_option_update, available_commands,  │
│  │     session_info_update                        │
│  ├── session/request_permission (permissions)     │
│  ├── session/elicitation (user dialogs)           │
│  ├── session/ask_user (user input)                │
│  └── MCP tool calls (via HTTP to SDK)             │
└───────────────────────────────────────────────────┘
```

## License

MIT
