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

    [JsonPropertyName("mcpServer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? McpServer { get; set; }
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

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Result { get; set; }

    [JsonPropertyName("isError")]
    public bool IsError { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }
}
