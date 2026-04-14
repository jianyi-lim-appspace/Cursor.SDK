using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class AssistantIntentEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "assistant.intent";
    [JsonPropertyName("data")] public required AssistantIntentData Data { get; set; }
}

public partial class AssistantIntentData
{
    [JsonPropertyName("intent")]
    public required string Intent { get; set; }
}
