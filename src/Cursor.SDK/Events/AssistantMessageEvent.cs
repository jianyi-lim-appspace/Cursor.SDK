using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class AssistantMessageEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.message";
    [JsonPropertyName("data")] public required AssistantMessageData Data { get; set; }
}

public partial class AssistantMessageData
{
    [JsonPropertyName("content")]
    public required string Content { get; set; }

    [JsonPropertyName("reasoningText")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReasoningText { get; set; }

    [JsonPropertyName("messageId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MessageId { get; set; }
}
