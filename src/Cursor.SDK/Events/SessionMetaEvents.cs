using System.Text.Json.Serialization;

namespace Cursor.SDK;

public partial class SessionUsageInfoEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.usage_info";
    [JsonPropertyName("data")] public required SessionUsageInfoData Data { get; set; }
}

public partial class SessionUsageInfoData
{
    [JsonPropertyName("tokenLimit")]
    public required double TokenLimit { get; set; }

    [JsonPropertyName("currentTokens")]
    public required double CurrentTokens { get; set; }

    [JsonPropertyName("messagesLength")]
    public required double MessagesLength { get; set; }

    [JsonPropertyName("systemTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SystemTokens { get; set; }

    [JsonPropertyName("conversationTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ConversationTokens { get; set; }
}

public partial class SessionCompactionStartEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.compaction_start";
    [JsonPropertyName("data")] public required SessionCompactionStartData Data { get; set; }
}

public partial class SessionCompactionStartData
{
    [JsonPropertyName("systemTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SystemTokens { get; set; }

    [JsonPropertyName("conversationTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ConversationTokens { get; set; }
}

public partial class SessionCompactionCompleteEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.compaction_complete";
    [JsonPropertyName("data")] public required SessionCompactionCompleteData Data { get; set; }
}

public partial class SessionCompactionCompleteData
{
    [JsonPropertyName("success")]
    public required bool Success { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }

    [JsonPropertyName("preCompactionTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PreCompactionTokens { get; set; }

    [JsonPropertyName("postCompactionTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PostCompactionTokens { get; set; }

    [JsonPropertyName("summaryContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SummaryContent { get; set; }
}

public partial class SessionMcpServersLoadedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.mcp_servers_loaded";
    [JsonPropertyName("data")] public required SessionMcpServersLoadedData Data { get; set; }
}

public partial class SessionMcpServersLoadedData
{
    [JsonPropertyName("servers")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Servers { get; set; }
}

public partial class SessionMcpServerStatusChangedEvent : SessionEvent
{
    [JsonIgnore] public override string Type => "session.mcp_server_status_changed";
    [JsonPropertyName("data")] public required SessionMcpServerStatusChangedData Data { get; set; }
}

public partial class SessionMcpServerStatusChangedData
{
    [JsonPropertyName("serverName")]
    public required string ServerName { get; set; }

    [JsonPropertyName("status")]
    public required string Status { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Error { get; set; }
}
