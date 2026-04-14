using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class SessionStartEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.start";
    [JsonPropertyName("data")] public required SessionStartData Data { get; set; }
}

public partial class SessionStartData
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }

    [JsonPropertyName("version")]
    public double Version { get; set; }

    [JsonPropertyName("producer")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Producer { get; set; }

    [JsonPropertyName("selectedModel")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SelectedModel { get; set; }
}

public partial class SessionIdleEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.idle";
    [JsonPropertyName("data")] public required SessionIdleData Data { get; set; }
}

public partial class SessionIdleData
{
    [JsonPropertyName("aborted")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Aborted { get; set; }
}

public partial class SessionErrorEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.error";
    [JsonPropertyName("data")] public required SessionErrorData Data { get; set; }
}

public partial class SessionErrorData
{
    [JsonPropertyName("errorType")]
    public required string ErrorType { get; set; }

    [JsonPropertyName("message")]
    public required string Message { get; set; }

    [JsonPropertyName("statusCode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? StatusCode { get; set; }

    [JsonPropertyName("stack")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Stack { get; set; }
}

public partial class AbortEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "abort";
    [JsonPropertyName("data")] public required AbortData Data { get; set; }
}

public partial class AbortData
{
    [JsonPropertyName("reason")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; set; }
}

public partial class UserMessageEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "user.message";
    [JsonPropertyName("data")] public required UserMessageData Data { get; set; }
}

public partial class UserMessageData
{
    [JsonPropertyName("content")]
    public required string Content { get; set; }

    [JsonPropertyName("source")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; set; }
}
