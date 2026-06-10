# Cursor.SDK ↔ Claude.SDK Gap Analysis & Parity Plan

**Date:** 2026-06-10
**Baseline:** Cursor.SDK v0.1.12 vs Claude.SDK v0.1.44
**Direction:** Bring Cursor.SDK up to Claude.SDK's API surface (both follow the Copilot SDK contract; Claude.SDK is the more mature reference).

---

## 1. Architecture comparison

| Aspect | Cursor.SDK | Claude.SDK |
|---|---|---|
| Transport | ACP (JSON-RPC 2.0 over stdio), one long-lived `agent acp` process shared by all sessions | NDJSON `stream-json` protocol, one `claude -p` process **per session** |
| Event dispatch | Direct dispatch from transport read loop | `Channel<SessionEvent>` → dedicated dispatch loop (backpressure-safe) |
| Custom tools | In-process HTTP MCP server (`cursor-sdk-tools`) | In-process HTTP MCP server (`claude-sdk-tools`) — same pattern ✅ |
| Persistence | `~/.cursor/chats/{md5(cwd)}/store.db` (SQLite) | `~/.claude/projects/<cwd-hash>/<sessionId>.jsonl` |
| Copilot alignment | Partial (`SessionConfig`, `PermissionRequestResultKind`, `ReasoningEffort` already aligned) | Full (`CopilotAligned.cs`: hooks, handlers, attachment types) |

The transports differ fundamentally (ACP vs stream-json) — the plan targets **API-surface parity**, not transport changes.

## 2. Already at parity (no work needed)

- `CreateSessionAsync` / `ResumeSessionAsync` / `ListSessionsAsync` / `DeleteSessionAsync`
- `SendAsync` / `SendAndWaitAsync` (120s default timeout) / `On(handler)` / `SetModelAsync`
- `SessionConfig.Tools` via `AIFunction` + in-process MCP server
- External MCP servers (stdio + HTTP)
- `OnPermissionRequest` / `OnElicitationRequest` / `OnUserInputRequest` handlers
- `SystemMessageConfig` (Append/Replace vs Append/Override — naming only)
- `ReasoningEffort` (string, just added uncommitted)
- Core events: message/delta, reasoning/delta, tool start/complete, session start/idle/error, compaction, usage
- Cursor-only extras to keep: `InfiniteSessionConfig`, `GetUsageMetricsAsync`, MCP status events, `SessionListFilter`

## 3. Gap inventory

### A. SDK-layer gaps (implementable without CLI support)

| # | Gap | Claude.SDK reference | Notes |
|---|---|---|---|
| A1 | **Decoupled event dispatch** (`Channel<SessionEvent>` + dispatch loop) | `ClaudeSession.cs` | Cursor dispatches handlers inline; slow handlers can stall the ACP read loop |
| A2 | **`SessionConfig.OnEvent` pre-registration** | `ClaudeSessionConfig` | Handler attached before session creation returns; sees `SessionStartEvent` |
| A3 | **`SessionHooks`** (`OnPreToolUse`, `OnPostToolUse`, `OnUserPromptSubmitted`, `OnSessionStart`, `OnSessionEnd`, `OnErrorOccurred` + `ErrorStrategy`) | `CopilotAligned.cs` | Pure SDK layer — synthesized from existing events/lifecycle |
| A4 | **`InterruptAsync` vs `AbortAsync` distinction** | `ClaudeSession` | Cursor has only `AbortAsync` (→ `session/cancel`). Add `InterruptAsync` (cancel turn, session stays usable) and make `AbortAsync` emit `AbortEvent` |
| A5 | **`MessageOptions` enrichment**: `Attachments` (images), `Mode`, `Clone()` | `Types.cs`, `CopilotAligned.cs` | ACP `PromptCapabilities.Image` exists — wire image `ContentBlock`s into `session/prompt` |
| A6 | **`Clone()` + protected copy ctors** on `SessionConfig`/`ResumeSessionConfig`/`MessageOptions` | MIGRATION.md | Extensibility contract |
| A7 | **Per-session `WorkingDirectory`** on `SessionConfig` | `ClaudeSessionConfig` | Cursor only has client-level `Cwd`; ACP `session/new` accepts `cwd` per session |
| A8 | **Event pairs**: `PermissionRequestedEvent`/`PermissionCompletedEvent`, `UserInputRequestedEvent`/`UserInputCompletedEvent` | `SessionEvents.cs` | Emit around the existing handler invocations |
| A9 | **Turn events**: `AssistantTurnStartEvent` / `AssistantTurnEndEvent` | `SessionEvents.cs` | Synthesize from `session/prompt` send → stop-reason result |
| A10 | **`ToolExecutionProgressEvent`** | `SessionEvents.cs` | Map ACP `tool_call_update` with `in_progress` status (currently only terminal updates surface) |
| A11 | **`ToolInvocationTimeout`** on `SessionConfig` (default 120s) | `ClaudeSessionConfig` | Enforce in `InProcessMcpServer.tools/call` |
| A12 | **`DurationMs` on `ToolExecutionCompleteEvent`** | EventTranslator `_toolStartTimes` | Correlate start/complete timestamps |
| A13 | **Permission handler presets** beyond `ApproveAll` (e.g. `DenyAll`, plan-mode read-only) | `PermissionMode` enum analog | Cursor has no permission modes in ACP; presets + `SetModeAsync("plan")` cover the use cases |
| A14 | **`SlashCommandApi`** (`session.Commands.Available` / `ExecuteAsync` / `ExecuteAndWaitAsync`) | `ClaudeCommands.cs` | Cursor already receives `available_commands_update` → `CommandsChangedEvent`; wrap it |
| A15 | **`RenameSessionAsync(sessionId, title)`** | `ClaudeClient` | Cursor has `SessionTitleChangedEvent` + `SessionMetadata.Name`; investigate ACP/`store.db` write path |
| A16 | **Synthesized subagent events** (`SubagentStartedEvent`/`SubagentCompletedEvent`) | `SessionEvents.cs` | Cursor usage data already carries `Initiator="sub-agent"` + `ParentToolCallId`; derive events from tool kinds/parents |

### B. CLI/ACP-dependent gaps (verify Cursor CLI support first)

| # | Gap | Claude.SDK mechanism | Cursor feasibility |
|---|---|---|---|
| B1 | **Structured output** (`OutputFormat = JsonSchemaOutputFormat`) | `--json-schema` flag | No known ACP equivalent. Fallback: system-prompt + post-validation emulation in SDK (validate, retry-once). Spike required |
| B2 | **Tool allow/deny lists** (`AvailableTools` / `ExcludedTools`) | CLI flags | Cursor MCP configs support per-server `Tools` filter; no global builtin-tool filter known. Spike: `session/set_config_option` / CLI flags |
| B3 | **Custom agents** (`CustomAgents` + `AgentDefinition`) | `--agents <json>` | Unknown for cursor-agent. Spike; defer if unsupported |
| B4 | **Session persistence opt-out** (`PersistSession=false`) | `--no-session-persistence` | Check cursor-agent flags |
| B5 | **`LoginAsync` / `LogoutAsync`** | `claude auth login/logout` (TTY) | cursor-agent has `login`/`logout` commands; wrap with TTY caveats |
| B6 | **Config isolation** (`ConfigDir` + env var) | `CLAUDE_CONFIG_DIR` | Check for a `CURSOR_CONFIG_DIR` equivalent |
| B7 | **Rate-limit / retry events** (`RateLimitEvent`, `ApiRetryEvent`) | stream-json messages | Only if ACP surfaces equivalents; otherwise skip |

### C. Not applicable to Cursor.SDK (explicitly out of scope)

- **`RouterConfig` / `ExternalProviders` / `ApiTranslationProxy` / `OpenAiTranslation`** — Claude.SDK's multi-provider routing (Gemini/OpenAI/Bedrock/Vertex) works by overriding `ANTHROPIC_BASE_URL`. Cursor's backend routes models server-side; there is no equivalent injection point.
- **`ClaudeOAuth` PKCE flow** — Anthropic-specific OAuth endpoints. Cursor auth is API-key or `agent login`.
- **`GetStoredCredentialsAsync` / `SaveStoredCredentialsAsync`** — tied to Claude's `.credentials.json`.

## 4. Implementation plan

### Phase 1 — Runtime robustness & contract alignment (SDK-only, highest value)

1. **Channel-based event dispatch** (A1): in `CursorSession`, replace inline handler invocation with an unbounded `Channel<SessionEvent>` consumed by a dedicated dispatch task; drain on `DisposeAsync`. Files: `src/Cursor.SDK/CursorSession.cs`.
2. **`OnEvent` pre-registration** (A2): add `SessionConfig.OnEvent` / `ResumeSessionConfig.OnEvent`; subscribe before `session/new` is sent in `CursorClient.CreateSessionAsync`.
3. **`SessionHooks`** (A3): new `SessionHooks.cs` mirroring Claude's `CopilotAligned.cs` (same type names/signatures: `PreToolUseContext`, `PostToolUseContext`, `UserPromptSubmittedContext`, `SessionLifecycleContext`, `SessionErrorContext`, `ErrorStrategy`). Wire:
   - `OnPreToolUse` ← before `ToolExecutionStartEvent` dispatch (observer, matching Claude's current behavior)
   - `OnPostToolUse` ← on `ToolExecutionCompleteEvent` (with `DurationMs`, A12)
   - `OnUserPromptSubmitted` ← in `SendAsync` before `session/prompt` (string return rewrites prompt)
   - `OnSessionStart`/`OnSessionEnd` ← session ctor / `DisposeAsync`
   - `OnErrorOccurred` ← on `SessionErrorEvent`/ACP errors
4. **`InterruptAsync`** (A4) + `AbortAsync` emits `AbortEvent`.
5. **Event pairs and turn events** (A8, A9, A10): `PermissionRequested/Completed`, `UserInputRequested/Completed`, `AssistantTurnStart/End`, `ToolExecutionProgressEvent`. Add to `Events/`, register in `CursorJsonContext`.
6. **Tests:** dispatch-loop ordering test, hook firing tests, interrupt-then-resume-turn test.

### Phase 2 — Config & message surface parity

1. **`MessageOptions`**: `Attachments` (`UserMessageAttachment` with path/media-type/data), `Mode`, `Clone()` (A5, A6). Map image attachments to ACP image `ContentBlock`s gated on `PromptCapabilities.Image`; throw a clear `CursorException` when unsupported.
2. **`Clone()` + copy ctors** on `SessionConfig`/`ResumeSessionConfig` (A6); unseal the classes (match Claude.SDK's `virtual Clone()` pattern).
3. **Per-session `WorkingDirectory`** (A7): `SessionConfig.WorkingDirectory` → ACP `session/new` `cwd`; keep `CursorClientOptions.Cwd` as default. Note: workspace-hash session listing must account for per-session cwd.
4. **`ToolInvocationTimeout`** (A11) in `InProcessMcpServer`.
5. **`SlashCommandApi`** (A14): `CursorSession.Commands` populated from `CommandsChangedEvent`; `ExecuteAsync("/cmd", args)` sends prompt-with-command.
6. **Permission presets** (A13): `PermissionHandler.DenyAll`, `PermissionHandler.ApproveReads` etc.
7. **Tests:** clone semantics, attachment serialization, slash-command round trip (integration).

### Phase 3 — CLI capability spikes, then implement what's supported

For each B-item, a short spike against the installed `agent` CLI (check `agent --help`, ACP `initialize` capabilities, `session/set_config_option` option list), then implement or document as unsupported:

1. **B1 structured output** — if no native support, ship SDK-side emulation: `SessionConfig.OutputFormat` + schema-in-system-prompt + response validation with one retry; mark `[Experimental]`.
2. **B2 tool filters** — expose `AvailableTools`/`ExcludedTools` if a config option exists; otherwise document MCP per-server `Tools` filter as the supported path.
3. **B3 custom agents** — implement only if cursor-agent supports agent definitions.
4. **B4 persistence opt-out**, **B6 config isolation** — flag/env checks.
5. **B5 `LoginAsync`/`LogoutAsync`** — wrap `agent login`/`agent logout`, return `LoginResult`/`AuthStatus`-shaped results consistent with Claude.SDK naming.
6. **A15 `RenameSessionAsync`** — via ACP if an option exists, else `store.db` write (risky — only if schema is stable; otherwise drop).
7. **A16 subagent events** — synthesize from `ParentToolCallId`/`Initiator` once verified against real traffic.

### Phase 4 — Docs, tests, release

1. **MIGRATION.md** for Cursor.SDK documenting new surface and any renames (e.g. if adopting `WorkingDirectory` alongside `Cwd`, mark `Cwd` `[Obsolete]` on options? — decide; Claude.SDK chose hard rename, but Cursor.SDK can deprecate gradually).
2. **Integration test parity** with Claude.SDK's suite: `Integration_StreamingTest`, `Integration_ToolsTest` equivalents (Cursor currently has unit tests only).
3. **README** feature matrix update + sample updates (`Cursor.SDK.Example`: hooks, attachments, slash commands).
4. Version bump to 0.2.0 (surface additions), changelog.

## 5. Suggested sequencing & estimates

| Phase | Scope | Est. effort |
|---|---|---|
| 1 | Dispatch channel, hooks, OnEvent, interrupt, new events | 2–3 days |
| 2 | MessageOptions/attachments, Clone, per-session cwd, slash commands, timeouts | 2–3 days |
| 3 | CLI spikes + supported subset (login, persistence, structured-output emulation) | 2–4 days (spike-dependent) |
| 4 | Docs, integration tests, release | 1–2 days |

Phases 1 and 2 are independent of CLI capabilities and can start immediately. Phase 3 items should each begin with a 30-minute spike before committing to the API.

---

## 6. CLI capability probe results (2026-06-10)

Probed `cursor-agent 2026.04.14-ee4b43a` via `agent --help` and a live `agent acp`
initialize + `session/new` handshake.

| Item | Verdict | Evidence |
|---|---|---|
| Image attachments (B-adjacent, A5) | ✅ Supported | `promptCapabilities.image = true` |
| Modes | ✅ Supported | `agent`, `plan`, `ask` advertised in `session/new` |
| Config options | ⚠️ Only `mode` + `model` | `session/new.configOptions`; `reasoningEffort` is NOT a config option — effort is embedded in the model id (e.g. `claude-fable-5[...,effort=high]`) |
| Login/logout/status (B5) | ✅ Supported | `agent login`, `agent logout`, `agent status --format json` (returns `isAuthenticated`, `userInfo.email`) |
| Structured output (B1) | ❌ Not supported | No `--json-schema` flag, no ACP equivalent |
| Tool allow/deny lists (B2) | ❌ Not supported | No CLI flag or config option; only per-MCP-server `Tools` filter |
| Custom agents (B3) | ❌ Not supported | No `--agents` flag |
| Persistence opt-out (B4) | ❌ Not supported | No flag |
| Session rename (A15) | ❌ Not supported | `session/rename`, `session/set_session_name` → method not found |
| Config isolation (B6) | ❌ Not found | No documented `CURSOR_CONFIG_DIR` equivalent |

## 7. Implementation status (2026-06-10)

Implemented (build clean, 95 tests passing, end-to-end smoke test OK):

- **A1** Channel-based event dispatch (`Channel<SessionEvent>` + dedicated dispatch loop, drained on dispose) — `CursorSession.cs`
- **A2** `SessionConfig.OnEvent` / `ResumeSessionConfig.OnEvent` pre-registration; `SessionStartEvent` synthesized by `CursorClient.CreateSessionAsync`
- **A3** `SessionHooks` (`OnPreToolUse`, `OnPostToolUse`, `OnUserPromptSubmitted` with prompt rewrite, `OnSessionStart`, `OnSessionEnd`, `OnErrorOccurred` + `ErrorStrategy`) — `SessionHooks.cs`
- **A4** `InterruptAsync` (cancel, session stays usable); `AbortAsync` = interrupt + `AbortEvent`
- **A5/A6** `MessageOptions.Attachments` (image content blocks, gated on `promptCapabilities.image`), `Mode`, `Clone()`; `Clone()` + protected copy ctors on `SessionConfig`/`ResumeSessionConfig`; `UserMessageAttachment.FromFile()`
- **A7** `SessionConfig.WorkingDirectory` → per-session ACP `cwd`
- **A8** `PermissionRequestedEvent`/`PermissionCompletedEvent`, `UserInputRequestedEvent`/`UserInputCompletedEvent`
- **A9** `AssistantTurnStartEvent`/`AssistantTurnEndEvent` (with ACP stop reason)
- **A10** `ToolExecutionProgressEvent` from `tool_call_update` in-progress states
- **A11** `SessionConfig.ToolInvocationTimeout` enforced in `InProcessMcpServer` (default 120s)
- **A12** `DurationMs` on `ToolExecutionCompleteEvent`
- **A13** `PermissionHandler.DenyAll` preset
- **A14** `CursorSession.Commands` (`SlashCommandApi` with `Available`, `ExecuteAsync`, `ExecuteAndWaitAsync`)
- **B5** `CursorClient.LoginAsync`/`LogoutAsync`; `GetAuthStatusAsync` now uses `agent status --format json` (adds `Email`)
- **Fix** `ReasoningEffort` no longer sends an invalid `reasoningEffort` config option — it is applied only if the agent advertises it, otherwise a warning is logged (current builds embed effort in the model id)

Not implemented (CLI does not support — revisit on new agent releases): structured output (B1), tool allow/deny lists (B2), custom agents (B3), persistence opt-out (B4), config isolation (B6), session rename (A15). A16 (synthesized subagent events) deferred until verified against real subagent traffic.
