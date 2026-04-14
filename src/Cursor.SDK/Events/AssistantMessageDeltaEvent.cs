using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class AssistantMessageDeltaEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.message_delta";
    [JsonPropertyName("data")] public required AssistantMessageDeltaData Data { get; set; }
}

public partial class AssistantMessageDeltaData
{
    [JsonPropertyName("deltaContent")]
    public required string DeltaContent { get; set; }

    [JsonPropertyName("messageId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MessageId { get; set; }
}
