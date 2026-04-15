# Cursor.SDK

A .NET 10 SDK for programmatic control of the [Cursor AI](https://cursor.com) agent. Wraps the Cursor CLI (`cursor-agent`) over stdio NDJSON, mirroring the GitHub Copilot SDK API surface for drop-in compatibility.

> **Note:** This SDK is in preview and may change in breaking ways.

## Requirements

- .NET 10
- [Cursor](https://cursor.com) installed, or the `agent` binary available at `~/.local/bin/agent`
- A Cursor API key (`crsr_...`) from [cursor.com/settings](https://cursor.com/settings)

## Installation

```bash
dotnet add package Cursor.SDK
```

## Run the Sample

Try the interactive chat sample (from the repo root):

```bash
cd samples/Cursor.SDK.Example
dotnet run
```

## Quick Start

```csharp
using Cursor.SDK;

// Create and start client
await using var client = new CursorClient(new CursorClientOptions
{
    CursorToken = "crsr_...", // or set CURSOR_API_KEY env var
});
await client.StartAsync();

// Create a session (OnPermissionRequest is required)
await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

// Wait for response using session.idle event
var done = new TaskCompletionSource();

session.On(evt =>
{
    if (evt is AssistantMessageEvent msg)
    {
        Console.WriteLine(msg.Data.Content);
    }
    else if (evt is SessionIdleEvent)
    {
        done.SetResult();
    }
});

// Send a message and wait for completion
await session.SendAsync(new MessageOptions { Prompt = "What is 2+2?" });
await done.Task;
```

Or use `SendAndWaitAsync` for a simpler one-shot pattern:

```csharp
var response = await session.SendAndWaitAsync(new MessageOptions
{
    Prompt = "Explain async/await in C# in one sentence."
});

Console.WriteLine(response?.Data.Content);
```

## API Reference

### CursorClient

#### Constructor

```csharp
new CursorClient(CursorClientOptions? options = null)
```

**Options:**

- `CliPath` — Path to the `agent` binary. Also read from `CURSOR_AGENT_PATH` env var. Defaults to `~/.local/bin/agent`.
- `CursorToken` — Cursor API key. Also read from `CURSOR_API_KEY` env var. When set, `UseLoggedInUser` defaults to `false`.
- `UseLoggedInUser` — Whether to use the logged-in Cursor user for authentication (default: `true`). Automatically `false` when `CursorToken` is provided.
- `Cwd` — Working directory for CLI processes.
- `Environment` — Additional environment variables passed to each CLI process.
- `Logger` — `ILogger` instance for SDK diagnostics.
- `AutoStart` — Validate the CLI automatically on first use (default: `true`).
- `OnListModels` — Custom handler for listing available models.

#### Methods

##### `StartAsync(): Task`

Validates that the CLI binary is available. Call this before creating sessions, or set `AutoStart = true` (default).

##### `StopAsync(): Task`

Gracefully disposes all active sessions and clears the session registry.

##### `ForceStopAsync(): Task`

Alias for `StopAsync()`. Included for API parity.

##### `GetAuthStatusAsync(): Task<GetAuthStatusResponse>`

Probes authentication by listing models. Returns `IsAuthenticated` and `AuthType` (`"api-key"` or `"interactive"`).

```csharp
var auth = await client.GetAuthStatusAsync();
Console.WriteLine(auth.IsAuthenticated); // true/false
Console.WriteLine(auth.AuthType);        // "api-key" or "interactive"
```

##### `ListModelsAsync(): Task<List<ModelInfo>>`

Returns available Cursor/Claude models with their billing multipliers.

```csharp
var models = await client.ListModelsAsync();
foreach (var model in models)
    Console.WriteLine($"{model.Id} — multiplier: {model.Billing?.Multiplier}x");
```

##### `CreateSessionAsync(SessionConfig config): Task<CursorSession>`

Create a new conversation session.

**Config:**

- `SessionId` — Custom session ID. A UUID is auto-generated if omitted.
- `Model` — Model to use (e.g., `"claude-sonnet-4-5"`, `"claude-opus-4"`).
- `Streaming` — Enable streaming of partial response chunks via `AssistantMessageDeltaEvent` (default: `true`).
- `Tools` — Custom `AIFunction` tools that the agent can invoke mid-generation.
- `SystemMessage` — System message customization (see [System Message Customization](#system-message-customization)).
- `InfiniteSessions` — Configure automatic context compaction (see [Infinite Sessions](#infinite-sessions)).
- `McpServers` — MCP server definitions keyed by server name (see [MCP Servers](#mcp-servers)).
- `OnPermissionRequest` — **Required.** Handler called before each tool execution. Use `PermissionHandler.ApproveAll` to allow everything. See [Permission Handling](#permission-handling).
- `OnElicitationRequest` — Handler for structured UI input requests from the agent. See [Elicitation Requests](#elicitation-requests).
- `OnUserInputRequest` — Handler for freeform user questions from the agent (`ask_user` tool). See [User Input Requests](#user-input-requests).

##### `ResumeSessionAsync(string sessionId, ResumeSessionConfig? config = null): Task<CursorSession>`

Resume an existing session by its ID.

**ResumeSessionConfig:**

- `OnPermissionRequest` — **Required.** Permission handler for the resumed session.
- `Tools` — Updated tool set for the resumed session.
- `McpServers` — Updated MCP server definitions.
- `OnElicitationRequest` — Elicitation handler.
- `OnUserInputRequest` — User input handler.

##### `ListSessionsAsync(SessionListFilter? filter = null): Task<List<SessionMetadata>>`

List all sessions tracked during this client's lifetime.

**SessionListFilter:**

- `Cwd` — Filter sessions by working directory (case-insensitive).

```csharp
var sessions = await client.ListSessionsAsync(new SessionListFilter { Cwd = "/my/project" });
foreach (var s in sessions)
    Console.WriteLine($"{s.SessionId} — {s.Model} — created: {s.CreatedAt}");
```

##### `GetSessionMetadataAsync(string sessionId): Task<SessionMetadata?>`

Returns metadata for a single session, or `null` if the session ID is not known to this client.

```csharp
var meta = await client.GetSessionMetadataAsync("my-session-id");
if (meta is not null)
    Console.WriteLine($"Model: {meta.Model}, Last active: {meta.UpdatedAt}");
```

**SessionMetadata fields:** `SessionId`, `CreatedAt`, `UpdatedAt`, `Model`, `Cwd`.

##### `DeleteSessionAsync(string sessionId): Task`

Disposes and removes the session from the in-memory registry.

---

### CursorSession

Represents a single stateful conversation session.

#### Properties

- `SessionId` — The unique identifier for this session.

#### Methods

##### `On(Action<object> handler): IDisposable`

Subscribe to all session events. Returns an `IDisposable` that unsubscribes when disposed.

```csharp
using var subscription = session.On(evt =>
{
    if (evt is AssistantMessageEvent msg)
        Console.WriteLine(msg.Data.Content);
});
```

##### `SendAsync(MessageOptions options): Task<string>`

Send a message to the session. Returns a unique message ID for correlating events.

**Options:**

- `Prompt` — The message or prompt to send.

##### `SendAndWaitAsync(MessageOptions options, TimeSpan timeout = default): Task<AssistantMessageEvent?>`

Send a prompt and block until the assistant finishes responding. Default timeout: 120 seconds. Returns the final `AssistantMessageEvent`, or `null` if the session idled without producing a message.

##### `GetMessagesAsync(): Task<IReadOnlyList<SessionEvent>>`

Returns all events recorded for this session (the full conversation history).

##### `AbortAsync(): Task`

Abort the currently running generation by killing the CLI process. Emits an `AbortEvent`.

##### `DisposeAsync(): ValueTask`

Releases in-memory resources. Conversation data on disk is preserved so the session can be resumed later via `ResumeSessionAsync()`. To permanently delete session data, use `client.DeleteSessionAsync()`.

```csharp
// Preferred: automatic cleanup via await using
await using var session = await client.CreateSessionAsync(config);

// Alternative: explicit dispose
var session2 = await client.CreateSessionAsync(config);
await session2.DisposeAsync();
```

---

## Event Types

Sessions emit events through `session.On()`. Each event is a class inheriting from `SessionEvent`. Use pattern matching to handle specific types:

```csharp
session.On(evt =>
{
    switch (evt)
    {
        case AssistantMessageEvent msg:
            Console.WriteLine(msg.Data.Content);
            break;
        case AssistantMessageDeltaEvent delta:
            Console.Write(delta.Data.DeltaContent); // streaming chunk
            break;
        case ToolExecutionStartEvent toolStart:
            Console.WriteLine($"Tool started: {toolStart.Data.ToolName}");
            break;
        case ToolExecutionCompleteEvent toolDone:
            Console.WriteLine($"Tool done: {toolDone.Data.ToolName}, error: {toolDone.Data.IsError}");
            break;
        case SessionStartEvent start:
            Console.WriteLine($"Session started — model: {start.Data.SelectedModel}");
            break;
        case SessionIdleEvent:
            Console.WriteLine("Turn complete.");
            break;
        case SessionErrorEvent err:
            Console.WriteLine($"Error [{err.Data.ErrorType}]: {err.Data.Message}");
            break;
        case SessionMcpServersLoadedEvent:
            Console.WriteLine("MCP servers connected.");
            break;
        case UserMessageEvent user:
            Console.WriteLine($"User: {user.Data.Content}");
            break;
        case AbortEvent abort:
            Console.WriteLine($"Aborted: {abort.Data.Reason}");
            break;
    }
});
```

**Event reference:**

| Event | Source | Description |
|---|---|---|
| `AssistantMessageEvent` | CLI `assistant` | Final complete assistant response (`Data.Content`) |
| `AssistantMessageDeltaEvent` | CLI `assistant` | Streaming partial chunk (`Data.DeltaContent`) |
| `ToolExecutionStartEvent` | CLI `tool_call` | Tool call started (`Data.ToolName`, `Data.ToolCallId`) |
| `ToolExecutionCompleteEvent` | CLI `tool_call` | Tool call finished (`Data.IsError`, `Data.Result`) |
| `SessionStartEvent` | CLI `system` init | Session initialized (`Data.SessionId`, `Data.SelectedModel`) |
| `SessionIdleEvent` | CLI `result` | Turn complete — no more events for this prompt |
| `SessionErrorEvent` | CLI `result`/`error` | CLI reported an error (`Data.ErrorType`, `Data.Message`) |
| `SessionMcpServersLoadedEvent` | CLI `system` | MCP servers connected |
| `UserMessageEvent` | SDK | Echo of the user prompt sent |
| `AbortEvent` | SDK | Generation was aborted via `AbortAsync()` |

---

## Streaming

Enable streaming to receive assistant response chunks as they're generated:

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    Streaming = true,
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

var done = new TaskCompletionSource();

session.On(evt =>
{
    switch (evt)
    {
        case AssistantMessageDeltaEvent delta:
            // Streaming chunk — print incrementally
            Console.Write(delta.Data.DeltaContent);
            break;
        case AssistantMessageEvent msg:
            // Final message — complete content
            Console.WriteLine("\n--- Final ---");
            Console.WriteLine(msg.Data.Content);
            break;
        case SessionIdleEvent:
            done.SetResult();
            break;
    }
});

await session.SendAsync(new MessageOptions { Prompt = "Tell me a short story" });
await done.Task;
```

When `Streaming = true`:
- `AssistantMessageDeltaEvent` events carry incremental text in `DeltaContent`.
- Accumulate `DeltaContent` values to build the full response progressively.
- The final `AssistantMessageEvent` always contains the complete content regardless of streaming setting.

## Multi-Turn Conversations

Sessions automatically maintain context across turns — just keep calling `SendAndWaitAsync`:

```csharp
await session.SendAndWaitAsync(new MessageOptions { Prompt = "My name is Alice." });
var response = await session.SendAndWaitAsync(new MessageOptions { Prompt = "What is my name?" });
Console.WriteLine(response?.Data.Content); // "Your name is Alice."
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

## Infinite Sessions

By default, sessions enable automatic context compaction to prevent hitting the model's context window limit.

```csharp
// Default: infinite sessions enabled
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

// Disable infinite sessions
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    InfiniteSessions = new InfiniteSessionConfig { Enabled = false },
    OnPermissionRequest = PermissionHandler.ApproveAll,
});
```

When compaction runs, the session emits:
- `SessionUsageInfoEvent` — token usage snapshots.
- `SessionCompactionStartEvent` — compaction has begun.
- `SessionCompactionCompleteEvent` — compaction finished, includes pre/post token counts.

## Advanced Usage

### Manual Server Control

```csharp
var client = new CursorClient(new CursorClientOptions { AutoStart = false });

// Start manually
await client.StartAsync();

// Use client...

// Stop manually
await client.StopAsync();
```

### Tools

Expose your own functionality to the agent using `AIFunctionFactory` from `Microsoft.Extensions.AI`:

```csharp
using Microsoft.Extensions.AI;
using System.ComponentModel;

var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    Tools = [
        AIFunctionFactory.Create(
            async ([Description("Issue identifier")] string id) =>
            {
                var issue = await FetchIssueAsync(id);
                return issue;
            },
            "lookup_issue",
            "Fetch issue details from the issue tracker"),
    ],
});
```

When the agent invokes `lookup_issue`, the SDK automatically calls your handler and responds to the CLI. Handlers can return any JSON-serializable value.

### Multiple Sessions

```csharp
var session1 = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});
var session2 = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-opus-4",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

// Sessions are fully independent
await session1.SendAsync(new MessageOptions { Prompt = "Hello from session 1" });
await session2.SendAsync(new MessageOptions { Prompt = "Hello from session 2" });
```

### MCP Servers

Connect local or remote MCP servers to extend the agent's tool set:

```csharp
// Local MCP server (stdio)
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    McpServers = new Dictionary<string, object>
    {
        ["my-tools"] = new McpLocalServerConfig
        {
            Command = "node",
            Args = ["./mcp-server.js"],
            Env = new Dictionary<string, string> { ["API_KEY"] = "..." },
        },
    },
});

// Remote MCP server (HTTP)
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    McpServers = new Dictionary<string, object>
    {
        ["remote-tools"] = new McpRemoteServerConfig
        {
            Type = "http",
            Url = "https://my-mcp-server.example.com",
            Headers = new Dictionary<string, string> { ["Authorization"] = "Bearer ..." },
        },
    },
});
```

### System Message Customization

Append additional instructions to the default system prompt:

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    SystemMessage = new SystemMessageConfig
    {
        Content = @"
<workflow_rules>
- Always check for security vulnerabilities
- Suggest performance improvements when applicable
</workflow_rules>
"
    },
});
```

## Permission Handling

An `OnPermissionRequest` handler is **required** whenever you create or resume a session. The handler is called before the agent executes each tool (file writes, shell commands, custom tools, etc.) and must return a decision.

### Approve All (simplest)

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
});
```

### Custom Permission Handler

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = async (request, invocation) =>
    {
        // request.Kind           — type of operation: "shell", "write", "read", "mcp", "custom_tool", "url"
        // request.ToolCallId     — the tool call that triggered this request
        // request.ToolName       — name of the tool (for custom_tool / mcp)
        // request.FileName       — file being written (for write)
        // request.FullCommandText — full shell command text (for shell)

        if (request.Kind == "shell")
        {
            // Deny all shell commands
            return new PermissionRequestResult
            {
                Kind = PermissionRequestResultKind.DeniedInteractivelyByUser
            };
        }

        return new PermissionRequestResult { Kind = PermissionRequestResultKind.Approved };
    },
});
```

### Permission Result Kinds

| Value | Meaning |
|---|---|
| `PermissionRequestResultKind.Approved` | Allow the tool to run |
| `PermissionRequestResultKind.DeniedInteractivelyByUser` | User explicitly denied the request |
| `PermissionRequestResultKind.DeniedCouldNotRequestFromUser` | No approval rule matched and user could not be asked |
| `PermissionRequestResultKind.DeniedByRules` | Denied by a policy rule |
| `PermissionRequestResultKind.NoResult` | Leave the permission request unanswered |

## User Input Requests

Enable the agent to ask questions to the user using the `ask_user` tool by providing an `OnUserInputRequest` handler:

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    OnUserInputRequest = async (request, invocation) =>
    {
        // request.Question      — The question to ask
        // request.Choices       — Optional list of choices for multiple-choice
        // request.AllowFreeform — Whether freeform input is allowed (default: true)

        Console.WriteLine($"Agent asks: {request.Question}");
        if (request.Choices?.Count > 0)
            Console.WriteLine($"Choices: {string.Join(", ", request.Choices)}");

        var answer = Console.ReadLine() ?? string.Empty;
        return new UserInputResponse { Answer = answer, WasFreeform = true };
    },
});
```

## Elicitation Requests

Register an `OnElicitationRequest` handler to let your client present structured form dialogs on behalf of the agent:

```csharp
var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "claude-sonnet-4-5",
    OnPermissionRequest = PermissionHandler.ApproveAll,
    OnElicitationRequest = async (context) =>
    {
        // context.SessionId        — Session that triggered the request
        // context.Message          — Description of what information is needed
        // context.RequestedSchema  — JSON Schema describing the form fields
        // context.Mode             — "form" or "url"
        // context.ElicitationSource — Origin of the request (e.g., MCP server name)

        Console.WriteLine($"Elicitation from {context.ElicitationSource}: {context.Message}");

        // Present UI to the user and collect their response...
        return new ElicitationResult
        {
            Action = SessionUiElicitationResultAction.Accept,
            Content = new Dictionary<string, object>
            {
                ["region"] = "us-east",
                ["dryRun"] = true,
            },
        };
    },
});
```

## Error Handling

```csharp
try
{
    await using var session = await client.CreateSessionAsync(new SessionConfig
    {
        Model = "claude-sonnet-4-5",
        OnPermissionRequest = PermissionHandler.ApproveAll,
    });

    var response = await session.SendAndWaitAsync(new MessageOptions { Prompt = "Hello" });
}
catch (CursorSessionException ex)
{
    // Session-level error (e.g., model error, context limit exceeded)
    Console.Error.WriteLine($"Session error [{ex.ErrorType}]: {ex.Message}");
}
catch (TimeoutException ex)
{
    // SendAndWaitAsync timed out
    Console.Error.WriteLine($"Timeout: {ex.Message}");
}
catch (CursorException ex)
{
    // Other SDK errors
    Console.Error.WriteLine($"SDK error: {ex.Message}");
}
```

Alternatively, handle errors via events:

```csharp
session.On(evt =>
{
    if (evt is SessionErrorEvent err)
        Console.Error.WriteLine($"Error [{err.Data.ErrorType}]: {err.Data.Message}");
});
```

## How It Works

Each `SendAsync` call spawns a short-lived `cursor-agent` process:

```
dotnet app
    └─ CursorSession.SendAsync()
           └─ cursor-agent --output-format stream-json --trust --resume <id> --force --stream-partial-output <prompt>
                  stdout → NDJSON events → SessionEvents dispatched to On() handlers
```

- **Session continuity:** `--resume <sessionId>` is passed on every turn. The CLI creates a fresh session if the ID is unknown, or resumes the existing one.
- **Tool execution:** The Cursor CLI executes all built-in tools internally (bash, file editing, web search, etc.). `ToolExecutionStartEvent` / `ToolExecutionCompleteEvent` let you observe what the agent is doing.
- **Streaming:** `--stream-partial-output` causes partial assistant messages (with `timestamp_ms`) to be emitted during generation, translated to `AssistantMessageDeltaEvent`.

## API Surface

```
CursorClient
├── StartAsync()
├── StopAsync() / ForceStopAsync()
├── GetAuthStatusAsync()         → GetAuthStatusResponse
├── ListModelsAsync()            → List<ModelInfo>
├── GetQuotaAsync()              → object
├── CreateSessionAsync()         → CursorSession
├── ResumeSessionAsync()         → CursorSession
├── ListSessionsAsync()          → List<SessionMetadata>
├── GetSessionMetadataAsync()    → SessionMetadata?
└── DeleteSessionAsync()

CursorSession
├── SessionId                    (string)
├── On(Action<object>)           → IDisposable
├── SendAsync()                  → string (messageId)
├── SendAndWaitAsync()           → AssistantMessageEvent?
├── GetMessagesAsync()           → IReadOnlyList<SessionEvent>
├── AbortAsync()
└── DisposeAsync()
```

## License

MIT
