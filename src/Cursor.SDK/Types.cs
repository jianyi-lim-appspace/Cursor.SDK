using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Cursor.SDK;

// ── Connection ───────────────────────────────────────────────────────────────

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionState>))]
public enum ConnectionState
{
    [JsonStringEnumMemberName("disconnected")] Disconnected,
    [JsonStringEnumMemberName("connecting")]   Connecting,
    [JsonStringEnumMemberName("connected")]    Connected,
    [JsonStringEnumMemberName("error")]        Error
}

// ── Auth ─────────────────────────────────────────────────────────────────────

public sealed class GetAuthStatusResponse
{
    public bool IsAuthenticated { get; set; }
    public string? AuthType { get; set; }
}

// ── Models ───────────────────────────────────────────────────────────────────

public sealed class ModelInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ModelBilling? Billing { get; set; }

    /// <summary>
    /// Builds a <see cref="ModelInfo"/> with a display name: uses <paramref name="name"/> when non-empty,
    /// otherwise <paramref name="id"/> (ACP/CLI sometimes omit or blank the name field).
    /// </summary>
    internal static ModelInfo FromParts(string id, string? name) =>
        new()
        {
            Id = id,
            Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(),
        };
}

public sealed class ModelBilling
{
    public double Multiplier { get; set; }
}

// ── Sessions ─────────────────────────────────────────────────────────────────

public sealed class SessionMetadata
{
    public string SessionId { get; set; } = string.Empty;
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public string? Model { get; set; }
    public string? Cwd { get; set; }
    public string? Name { get; set; }
}

public sealed class SessionListFilter
{
    public string? Cwd { get; set; }
}

// ── Session configuration ────────────────────────────────────────────────────

public sealed class SystemMessageConfig
{
    /// <summary>How to apply the content: append to or replace the default system message.</summary>
    [JsonPropertyName("mode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SystemMessageMode? Mode { get; set; }

    /// <summary>Custom system message content.</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; set; }
}

/// <summary>How the system message content is applied.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SystemMessageMode>))]
public enum SystemMessageMode
{
    /// <summary>Append content to the default system message.</summary>
    [JsonStringEnumMemberName("append")] Append,

    /// <summary>Replace the default system message entirely.</summary>
    [JsonStringEnumMemberName("replace")] Replace,
}

public sealed class InfiniteSessionConfig
{
    /// <summary>Whether infinite sessions (auto-compaction) are enabled.</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>Token ratio threshold at which background compaction starts (0.0-1.0).</summary>
    [JsonPropertyName("backgroundCompactionThreshold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BackgroundCompactionThreshold { get; set; }

    /// <summary>Token ratio threshold at which the context buffer is considered exhausted (0.0-1.0).</summary>
    [JsonPropertyName("bufferExhaustionThreshold")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? BufferExhaustionThreshold { get; set; }
}

public sealed class MessageOptions
{
    public required string Prompt { get; set; }
}

// ── MCP ──────────────────────────────────────────────────────────────────────

public sealed class McpRemoteServerConfig
{
    public string Type { get; set; } = "http";
    public string Url { get; set; } = string.Empty;
    public Dictionary<string, string>? Headers { get; set; }
    public List<string>? Tools { get; set; }
    public TimeSpan? Timeout { get; set; }
}

public sealed class McpLocalServerConfig
{
    public string Command { get; set; } = string.Empty;
    public List<string>? Args { get; set; }
    public Dictionary<string, string>? Env { get; set; }
    public string? Cwd { get; set; }
    public List<string>? Tools { get; set; }
    public string? Type { get; set; }
    public TimeSpan? Timeout { get; set; }
}

// ── Tool invocation context ───────────────────────────────────────────────────

public sealed class ToolInvocation
{
    public string SessionId { get; set; } = string.Empty;
    public string ToolCallId { get; set; } = string.Empty;
    public string ToolName { get; set; } = string.Empty;
    public object? Arguments { get; set; }
}

public delegate Task<object?> ToolHandler(ToolInvocation invocation);

// ── Permission ───────────────────────────────────────────────────────────────

public sealed class PermissionRequest
{
    public string? Kind { get; set; }
    public string? ToolCallId { get; set; }
    public string? ToolName { get; set; }
    public string? FileName { get; set; }
    public string? FullCommandText { get; set; }
}

public sealed class PermissionInvocation
{
    public string? SessionId { get; set; }
}

public sealed class PermissionRequestResult
{
    public PermissionRequestResultKind Kind { get; set; }
}

/// <summary>String-backed value type for permission results — mirrors the Copilot SDK struct exactly.</summary>
[System.Diagnostics.DebuggerDisplay("{Value,nq}")]
public readonly struct PermissionRequestResultKind : IEquatable<PermissionRequestResultKind>
{
    public static PermissionRequestResultKind Approved { get; } = new("approved");
    public static PermissionRequestResultKind DeniedByRules { get; } = new("denied-by-rules");
    public static PermissionRequestResultKind DeniedCouldNotRequestFromUser { get; } = new("denied-no-approval-rule-and-could-not-request-from-user");
    public static PermissionRequestResultKind DeniedInteractivelyByUser { get; } = new("denied-interactively-by-user");
    public static PermissionRequestResultKind NoResult { get; } = new("no-result");

    public string Value => _value ?? string.Empty;
    private readonly string? _value;
    public PermissionRequestResultKind(string value) => _value = value;

    public bool Equals(PermissionRequestResultKind other) => string.Equals(Value, other.Value, StringComparison.OrdinalIgnoreCase);
    public override bool Equals(object? obj) => obj is PermissionRequestResultKind other && Equals(other);
    public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Value);
    public override string ToString() => Value;
    public static bool operator ==(PermissionRequestResultKind l, PermissionRequestResultKind r) => l.Equals(r);
    public static bool operator !=(PermissionRequestResultKind l, PermissionRequestResultKind r) => !l.Equals(r);
}

public delegate Task<PermissionRequestResult> PermissionRequestHandler(PermissionRequest request, PermissionInvocation invocation);

// ── Elicitation ───────────────────────────────────────────────────────────────

public sealed class ElicitationContext
{
    public string? SessionId { get; set; }
    public string? Message { get; set; }
    public object? RequestedSchema { get; set; }
    public string? Mode { get; set; }
    public string? ElicitationSource { get; set; }
}

public sealed class ElicitationResult
{
    public SessionUiElicitationResultAction Action { get; set; }
    public Dictionary<string, object>? Content { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter<SessionUiElicitationResultAction>))]
public enum SessionUiElicitationResultAction
{
    [JsonStringEnumMemberName("accept")] Accept,
    [JsonStringEnumMemberName("decline")] Decline,
    [JsonStringEnumMemberName("cancel")] Cancel
}

public delegate Task<ElicitationResult> ElicitationHandler(ElicitationContext context);

// ── User Input ────────────────────────────────────────────────────────────────

public sealed class UserInputRequest
{
    public string? Question { get; set; }
    public List<string>? Choices { get; set; }
    public bool AllowFreeform { get; set; } = true;
}

public sealed class UserInputInvocation
{
    public string? SessionId { get; set; }
}

public sealed class UserInputResponse
{
    public string? Answer { get; set; }
    public bool WasFreeform { get; set; }
}

public delegate Task<UserInputResponse> UserInputHandler(UserInputRequest request, UserInputInvocation invocation);

// ── Session Capabilities ─────────────────────────────────────────────────────

/// <summary>Host capabilities reported by the agent.</summary>
public sealed class SessionCapabilities
{
    /// <summary>UI-related capabilities.</summary>
    public SessionUiCapabilities? Ui { get; set; }
}

/// <summary>UI-specific capability flags for a session.</summary>
public sealed class SessionUiCapabilities
{
    /// <summary>Whether the host supports interactive elicitation dialogs.</summary>
    public bool? Elicitation { get; set; }
}

// ── Session event handler ─────────────────────────────────────────────────────

public delegate void SessionEventHandler(SessionEvent evt);
