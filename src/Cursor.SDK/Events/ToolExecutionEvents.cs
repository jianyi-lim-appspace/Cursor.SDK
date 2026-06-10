using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cursor.SDK;

// ── Tool execution start ─────────────────────────────────────────────────────

public partial class ToolExecutionStartEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "tool.execution_start";
    [JsonPropertyName("data")] public required ToolExecutionStartData Data { get; set; }
}

public partial class ToolExecutionStartData
{
    [JsonPropertyName("toolCallId")]
    public required string ToolCallId { get; set; }

    [JsonPropertyName("toolName")]
    public required string ToolName { get; set; }

    [JsonPropertyName("arguments")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? Arguments { get; set; }

    [JsonPropertyName("mcpServerName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? McpServerName { get; set; }

    [JsonPropertyName("mcpToolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? McpToolName { get; set; }

    [JsonPropertyName("parentToolCallId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentToolCallId { get; set; }

    /// <summary>ACP tool kind: read, edit, delete, move, search, execute, think, fetch, other.</summary>
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
}

// ── Tool execution complete ──────────────────────────────────────────────────

public partial class ToolExecutionCompleteEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "tool.execution_complete";
    [JsonPropertyName("data")] public required ToolExecutionCompleteData Data { get; set; }
}

/// <summary>
/// Matches the Copilot SDK <c>ToolExecutionCompleteData</c> contract exactly.
/// The UI serializes <c>Data.Result</c> directly via <c>SafeSerialize</c>.
/// </summary>
public partial class ToolExecutionCompleteData
{
    [JsonPropertyName("toolCallId")]
    public required string ToolCallId { get; set; }

    [JsonPropertyName("success")]
    public required bool Success { get; set; }

    [JsonPropertyName("toolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    [JsonPropertyName("model")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Model { get; set; }

    [JsonPropertyName("interactionId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? InteractionId { get; set; }

    [JsonPropertyName("isUserRequested")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsUserRequested { get; set; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolExecutionCompleteResult? Result { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolExecutionCompleteError? Error { get; set; }

    [JsonPropertyName("toolTelemetry")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IDictionary<string, object>? ToolTelemetry { get; set; }

    [JsonPropertyName("parentToolCallId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentToolCallId { get; set; }

    /// <summary>ACP tool kind: read, edit, delete, move, search, execute, think, fetch, other.</summary>
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }

    /// <summary>Wall-clock duration of the tool execution in milliseconds, when known.</summary>
    [JsonPropertyName("durationMs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DurationMs { get; set; }

    // ── Backward compatibility ──

    /// <summary>Inverse of <see cref="Success"/>. Kept for backward compatibility.</summary>
    [JsonIgnore]
    public bool IsError
    {
        get => !Success;
        set => Success = !value;
    }
}

/// <summary>
/// Matches the Copilot SDK <c>ToolExecutionCompleteResult</c> contract.
/// Serialized directly by <c>SafeSerialize(Data.Result)</c> in the UI layer.
/// </summary>
public sealed class ToolExecutionCompleteResult
{
    /// <summary>Concise text result for LLM context (potentially truncated).</summary>
    [JsonPropertyName("content")]
    public required string Content { get; set; }

    /// <summary>Full detailed content for UI timeline display.</summary>
    [JsonPropertyName("detailedContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DetailedContent { get; set; }

    /// <summary>Structured content blocks (text, images, terminal, etc.).</summary>
    [JsonPropertyName("contents")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolExecutionCompleteContent[]? Contents { get; set; }
}

/// <summary>Matches the Copilot SDK <c>ToolExecutionCompleteError</c> contract.</summary>
public sealed class ToolExecutionCompleteError
{
    [JsonPropertyName("message")]
    public required string Message { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
}

/// <summary>
/// Polymorphic content block in a tool execution result.
/// Matches the Copilot SDK <c>ToolExecutionCompleteContent</c> contract.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ToolExecutionCompleteContentText), "text")]
public abstract class ToolExecutionCompleteContent;

public sealed class ToolExecutionCompleteContentText : ToolExecutionCompleteContent
{
    [JsonPropertyName("text")]
    public required string Text { get; set; }
}
