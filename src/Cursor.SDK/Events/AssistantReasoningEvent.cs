using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class AssistantReasoningEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.reasoning";
    [JsonPropertyName("data")] public required AssistantReasoningData Data { get; set; }
}

public partial class AssistantReasoningData
{
    [JsonPropertyName("content")]
    public required string Content { get; set; }
}

public partial class AssistantReasoningDeltaEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.reasoning_delta";
    [JsonPropertyName("data")] public required AssistantReasoningDeltaData Data { get; set; }
}

public partial class AssistantReasoningDeltaData
{
    [JsonPropertyName("deltaContent")]
    public required string DeltaContent { get; set; }
}
