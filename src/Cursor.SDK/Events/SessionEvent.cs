using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cursor.SDK;

/// <summary>Base class for all session events emitted during a <see cref="CursorSession"/>.</summary>
[DebuggerDisplay("{Type,nq} @ {Timestamp}")]
[JsonPolymorphic(
    TypeDiscriminatorPropertyName = "type",
    IgnoreUnrecognizedTypeDiscriminators = true)]
[JsonDerivedType(typeof(AbortEvent),                         "abort")]
[JsonDerivedType(typeof(AssistantIntentEvent),               "assistant.intent")]
[JsonDerivedType(typeof(AssistantUsageEvent),                "assistant.usage")]
[JsonDerivedType(typeof(AssistantMessageEvent),              "assistant.message")]
[JsonDerivedType(typeof(AssistantMessageDeltaEvent),         "assistant.message_delta")]
[JsonDerivedType(typeof(AssistantReasoningEvent),            "assistant.reasoning")]
[JsonDerivedType(typeof(AssistantReasoningDeltaEvent),       "assistant.reasoning_delta")]
[JsonDerivedType(typeof(AssistantTurnStartEvent),            "assistant.turn_start")]
[JsonDerivedType(typeof(AssistantTurnEndEvent),              "assistant.turn_end")]
[JsonDerivedType(typeof(CapabilitiesChangedEvent),           "capabilities.changed")]
[JsonDerivedType(typeof(CommandsChangedEvent),               "commands.changed")]
[JsonDerivedType(typeof(ConfigOptionUpdateEvent),            "config.option_update")]
[JsonDerivedType(typeof(PermissionRequestedEvent),           "permission.requested")]
[JsonDerivedType(typeof(PermissionCompletedEvent),           "permission.completed")]
[JsonDerivedType(typeof(SessionCompactionCompleteEvent),     "session.compaction_complete")]
[JsonDerivedType(typeof(SessionCompactionStartEvent),        "session.compaction_start")]
[JsonDerivedType(typeof(SessionErrorEvent),                  "session.error")]
[JsonDerivedType(typeof(SessionIdleEvent),                   "session.idle")]
[JsonDerivedType(typeof(SessionInfoEvent),                   "session.info")]
[JsonDerivedType(typeof(SessionMcpServerStatusChangedEvent), "session.mcp_server_status_changed")]
[JsonDerivedType(typeof(SessionMcpServersLoadedEvent),       "session.mcp_servers_loaded")]
[JsonDerivedType(typeof(SessionModeChangedEvent),            "session.mode_changed")]
[JsonDerivedType(typeof(SessionPlanChangedEvent),            "session.plan_changed")]
[JsonDerivedType(typeof(SessionStartEvent),                  "session.start")]
[JsonDerivedType(typeof(SessionTitleChangedEvent),           "session.title_changed")]
[JsonDerivedType(typeof(SessionUsageInfoEvent),              "session.usage_info")]
[JsonDerivedType(typeof(SessionWarningEvent),                "session.warning")]
[JsonDerivedType(typeof(ToolExecutionCompleteEvent),         "tool.execution_complete")]
[JsonDerivedType(typeof(ToolExecutionProgressEvent),         "tool.execution_progress")]
[JsonDerivedType(typeof(ToolExecutionStartEvent),            "tool.execution_start")]
[JsonDerivedType(typeof(UserInputRequestedEvent),            "user_input.requested")]
[JsonDerivedType(typeof(UserInputCompletedEvent),            "user_input.completed")]
[JsonDerivedType(typeof(UserMessageEvent),                   "user.message")]
public partial class SessionEvent
{
    [JsonPropertyName("id")]
    public Guid Id { get; set; }

    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; set; }

    [JsonPropertyName("parentId")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? ParentId { get; set; }

    /// <summary>When true, the event is transient and not persisted to the session event log on disk.</summary>
    [JsonPropertyName("ephemeral")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Ephemeral { get; set; }

    [JsonIgnore]
    public virtual string Type => "unknown";

    public static SessionEvent FromJson(string json) =>
        JsonSerializer.Deserialize<SessionEvent>(json, CursorJsonContext.Default.SessionEvent)!;

    public string ToJson() =>
        JsonSerializer.Serialize(this, CursorJsonContext.Default.SessionEvent);
}
