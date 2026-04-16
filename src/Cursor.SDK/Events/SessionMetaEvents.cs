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

    /// <summary>Token count from tool definitions.</summary>
    [JsonPropertyName("toolDefinitionsTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ToolDefinitionsTokens { get; set; }

    /// <summary>Whether this is the first usage_info event emitted in this session.</summary>
    [JsonPropertyName("isInitial")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? IsInitial { get; set; }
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

    /// <summary>Token count from tool definitions at compaction start.</summary>
    [JsonPropertyName("toolDefinitionsTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ToolDefinitionsTokens { get; set; }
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

    /// <summary>Number of messages before compaction.</summary>
    [JsonPropertyName("preCompactionMessagesLength")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PreCompactionMessagesLength { get; set; }

    /// <summary>Number of messages removed during compaction.</summary>
    [JsonPropertyName("messagesRemoved")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MessagesRemoved { get; set; }

    /// <summary>Number of tokens removed during compaction.</summary>
    [JsonPropertyName("tokensRemoved")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TokensRemoved { get; set; }

    /// <summary>LLM-generated summary of the compacted conversation history.</summary>
    [JsonPropertyName("summaryContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SummaryContent { get; set; }

    /// <summary>Checkpoint snapshot number created for recovery.</summary>
    [JsonPropertyName("checkpointNumber")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CheckpointNumber { get; set; }

    /// <summary>File path where the checkpoint was stored.</summary>
    [JsonPropertyName("checkpointPath")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CheckpointPath { get; set; }

    /// <summary>Token usage breakdown for the compaction LLM call.</summary>
    [JsonPropertyName("compactionTokensUsed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CompactionTokensUsed? CompactionTokensUsed { get; set; }

    /// <summary>Request tracing ID for the compaction LLM call.</summary>
    [JsonPropertyName("requestId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestId { get; set; }

    /// <summary>Token count from system message(s) after compaction.</summary>
    [JsonPropertyName("systemTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SystemTokens { get; set; }

    /// <summary>Token count from non-system messages after compaction.</summary>
    [JsonPropertyName("conversationTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ConversationTokens { get; set; }

    /// <summary>Token count from tool definitions after compaction.</summary>
    [JsonPropertyName("toolDefinitionsTokens")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ToolDefinitionsTokens { get; set; }
}

/// <summary>Token usage breakdown for a compaction LLM call.</summary>
public partial class CompactionTokensUsed
{
    /// <summary>Input tokens consumed by the compaction LLM call.</summary>
    [JsonPropertyName("input")]
    public required double Input { get; set; }

    /// <summary>Output tokens produced by the compaction LLM call.</summary>
    [JsonPropertyName("output")]
    public required double Output { get; set; }

    /// <summary>Cached input tokens reused in the compaction LLM call.</summary>
    [JsonPropertyName("cachedInput")]
    public required double CachedInput { get; set; }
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
