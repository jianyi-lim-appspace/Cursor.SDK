using System.Text.Json.Serialization;

namespace Cursor.SDK;

// ── Assistant turn lifecycle ─────────────────────────────────────────────────

public partial class AssistantTurnStartEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.turn_start";
    [JsonPropertyName("data")] public required AssistantTurnStartData Data { get; set; }
}

public partial class AssistantTurnStartData
{
    [JsonPropertyName("messageId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MessageId { get; set; }
}

public partial class AssistantTurnEndEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.turn_end";
    [JsonPropertyName("data")] public required AssistantTurnEndData Data { get; set; }
}

public partial class AssistantTurnEndData
{
    [JsonPropertyName("messageId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MessageId { get; set; }

    /// <summary>ACP stop reason for the turn (e.g. "end_turn", "cancelled").</summary>
    [JsonPropertyName("stopReason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? StopReason { get; set; }
}

// ── Tool execution progress ──────────────────────────────────────────────────

public partial class ToolExecutionProgressEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "tool.execution_progress";
    [JsonPropertyName("data")] public required ToolExecutionProgressData Data { get; set; }
}

public partial class ToolExecutionProgressData
{
    [JsonPropertyName("toolCallId")]
    public required string ToolCallId { get; set; }

    [JsonPropertyName("toolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    /// <summary>ACP tool call status (e.g. "in_progress").</summary>
    [JsonPropertyName("status")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; set; }

    /// <summary>Partial output produced so far, when available.</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; set; }
}

// ── Permission lifecycle ─────────────────────────────────────────────────────

public partial class PermissionRequestedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "permission.requested";
    [JsonPropertyName("data")] public required PermissionRequestedData Data { get; set; }
}

public partial class PermissionRequestedData
{
    [JsonPropertyName("toolCallId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolCallId { get; set; }

    [JsonPropertyName("toolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
}

public partial class PermissionCompletedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "permission.completed";
    [JsonPropertyName("data")] public required PermissionCompletedData Data { get; set; }
}

public partial class PermissionCompletedData
{
    [JsonPropertyName("toolCallId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolCallId { get; set; }

    [JsonPropertyName("toolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    /// <summary>Outcome of the permission request: "approved" or "denied".</summary>
    [JsonPropertyName("outcome")]
    public required string Outcome { get; set; }
}

// ── User input lifecycle ─────────────────────────────────────────────────────

public partial class UserInputRequestedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "user_input.requested";
    [JsonPropertyName("data")] public required UserInputRequestedData Data { get; set; }
}

public partial class UserInputRequestedData
{
    [JsonPropertyName("question")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Question { get; set; }

    [JsonPropertyName("choices")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Choices { get; set; }

    [JsonPropertyName("allowFreeform")]
    public bool AllowFreeform { get; set; }
}

public partial class UserInputCompletedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "user_input.completed";
    [JsonPropertyName("data")] public required UserInputCompletedData Data { get; set; }
}

public partial class UserInputCompletedData
{
    [JsonPropertyName("answer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Answer { get; set; }

    [JsonPropertyName("wasFreeform")]
    public bool WasFreeform { get; set; }
}
