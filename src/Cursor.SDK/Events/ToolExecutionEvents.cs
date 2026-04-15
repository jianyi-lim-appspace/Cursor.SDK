using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cursor.SDK;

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
    public JsonElement? Arguments { get; set; }

    /// <summary>MCP server name if this tool originates from an MCP server.</summary>
    [JsonPropertyName("mcpServerName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? McpServerName { get; set; }

    /// <summary>Original tool name on the MCP server (may differ from <see cref="ToolName"/>).</summary>
    [JsonPropertyName("mcpToolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? McpToolName { get; set; }

    /// <summary>ACP tool kind: read, edit, delete, move, search, execute, think, fetch, other.</summary>
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }
}

public partial class ToolExecutionCompleteEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "tool.execution_complete";
    [JsonPropertyName("data")] public required ToolExecutionCompleteData Data { get; set; }
}

public partial class ToolExecutionCompleteData
{
    [JsonPropertyName("toolCallId")]
    public required string ToolCallId { get; set; }

    [JsonPropertyName("toolName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ToolName { get; set; }

    /// <summary>Whether the tool execution succeeded. Matches Copilot SDK contract.</summary>
    [JsonPropertyName("success")]
    public bool Success { get; set; }

    /// <summary>Success result with content for the UI.</summary>
    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolExecutionResult? Result { get; set; }

    /// <summary>Error details on failure.</summary>
    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ToolExecutionError? Error { get; set; }

    /// <summary>ACP tool kind: read, edit, delete, move, search, execute, think, fetch, other.</summary>
    [JsonPropertyName("kind")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Kind { get; set; }

    // ── Backward compatibility ──

    /// <summary>Whether the tool execution failed. Inverse of <see cref="Success"/>.</summary>
    [JsonPropertyName("isError")]
    public bool IsError
    {
        get => !Success;
        set => Success = !value;
    }
}

/// <summary>Structured result from a completed tool execution.</summary>
public sealed class ToolExecutionResult
{
    /// <summary>Concise text result (potentially truncated for LLM context).</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; set; }

    /// <summary>Full detailed content for UI display.</summary>
    [JsonPropertyName("detailedContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DetailedContent { get; set; }
}

/// <summary>Error information from a failed tool execution.</summary>
public sealed class ToolExecutionError
{
    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; set; }
}
