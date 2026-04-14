using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cursor.SDK.Protocol;

// ────────────────────────────────────────────────────────────────────────────
// Cursor CLI stream-json message types (--output-format stream-json)
// Each stdout line is a JSON object with a "type" discriminator.
// Real Cursor CLI output format (confirmed via live testing):
//   system   — init/session metadata
//   user     — echo of the user prompt
//   assistant — partial (has timestamp_ms) or final (no timestamp_ms)
//   tool_call — subtype: "started" | "completed" (CLI handles tool execution internally)
//   result   — turn complete; includes usage stats
//   error    — fatal CLI error
// ────────────────────────────────────────────────────────────────────────────

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(AssistantStreamMessage),  "assistant")]
[JsonDerivedType(typeof(ToolCallStreamMessage),   "tool_call")]
[JsonDerivedType(typeof(ResultStreamMessage),     "result")]
[JsonDerivedType(typeof(ErrorStreamMessage),      "error")]
[JsonDerivedType(typeof(SystemStreamMessage),     "system")]
[JsonDerivedType(typeof(UserStreamMessage),       "user")]
internal abstract class StreamJsonMessage
{
    [JsonPropertyName("session_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SessionId { get; set; }
}

/// <summary>
/// Assistant text output. Partial messages (emitted during generation) include
/// <see cref="TimestampMs"/>; final messages do not.
/// </summary>
internal sealed class AssistantStreamMessage : StreamJsonMessage
{
    [JsonPropertyName("message")]
    public AssistantStreamMessagePayload? Message { get; set; }

    /// <summary>Top-level text content (used in some output formats).</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; set; }

    /// <summary>
    /// Present on partial/streaming messages; absent on the final complete message.
    /// Use this to distinguish <see cref="AssistantMessageDeltaEvent"/> from <see cref="AssistantMessageEvent"/>.
    /// </summary>
    [JsonPropertyName("timestamp_ms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TimestampMs { get; set; }
}

internal sealed class AssistantStreamMessagePayload
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "assistant";

    [JsonPropertyName("content")]
    public List<AssistantContentBlock>? Content { get; set; }
}

internal sealed class AssistantContentBlock
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }
}

/// <summary>
/// Tool call notification — the Cursor CLI executes all tools internally.
/// These messages are informational; no stdin response is required.
/// </summary>
internal sealed class ToolCallStreamMessage : StreamJsonMessage
{
    /// <summary>"started" or "completed"</summary>
    [JsonPropertyName("subtype")]
    public string? Subtype { get; set; }

    [JsonPropertyName("call_id")]
    public string? CallId { get; set; }

    /// <summary>Tool-specific payload keyed by tool type (e.g. "shellToolCall", "editFileCall").</summary>
    [JsonPropertyName("tool_call")]
    public JsonElement? ToolCall { get; set; }

    [JsonPropertyName("timestamp_ms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? TimestampMs { get; set; }
}

/// <summary>Final result — session turn complete with usage statistics.</summary>
internal sealed class ResultStreamMessage : StreamJsonMessage
{
    [JsonPropertyName("subtype")]
    public string? Subtype { get; set; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Result { get; set; }

    [JsonPropertyName("is_error")]
    public bool IsError { get; set; }

    [JsonPropertyName("duration_ms")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long DurationMs { get; set; }

    [JsonPropertyName("request_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestId { get; set; }

    [JsonPropertyName("usage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ResultUsage? Usage { get; set; }
}

/// <summary>Token usage reported by the Cursor CLI (camelCase field names).</summary>
internal sealed class ResultUsage
{
    [JsonPropertyName("inputTokens")]
    public long InputTokens { get; set; }

    [JsonPropertyName("outputTokens")]
    public long OutputTokens { get; set; }

    [JsonPropertyName("cacheReadTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long CacheReadTokens { get; set; }

    [JsonPropertyName("cacheWriteTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long CacheWriteTokens { get; set; }
}

/// <summary>Fatal CLI error.</summary>
internal sealed class ErrorStreamMessage : StreamJsonMessage
{
    [JsonPropertyName("error")]
    public ErrorPayload? Error { get; set; }
}

internal sealed class ErrorPayload
{
    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
}

/// <summary>System/init metadata from the CLI (session ID, model, auth source, etc.).</summary>
internal sealed class SystemStreamMessage : StreamJsonMessage
{
    [JsonPropertyName("subtype")]
    public string? Subtype { get; set; }

    [JsonPropertyName("apiKeySource")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ApiKeySource { get; set; }

    [JsonPropertyName("cwd")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Cwd { get; set; }

    [JsonPropertyName("model")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; set; }

    [JsonPropertyName("permissionMode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PermissionMode { get; set; }

    [JsonPropertyName("message")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Message { get; set; }

    [JsonPropertyName("mcp_servers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? McpServers { get; set; }
}

/// <summary>User message echo — the CLI echoes the prompt back on stdout.</summary>
internal sealed class UserStreamMessage : StreamJsonMessage
{
    [JsonPropertyName("message")]
    public UserStreamMessagePayload? Message { get; set; }
}

internal sealed class UserStreamMessagePayload
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user";

    [JsonPropertyName("content")]
    public JsonElement? Content { get; set; }
}
