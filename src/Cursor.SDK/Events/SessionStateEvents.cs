using System.Text.Json.Serialization;

namespace Cursor.SDK;

// ── Plan Changes ─────────────────────────────────────────────────────────────

/// <summary>Emitted when the session plan is created, updated, or deleted.</summary>
public partial class SessionPlanChangedEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "session.plan_changed";

    /// <summary>The <c>session.plan_changed</c> event payload.</summary>
    [JsonPropertyName("data")] public required SessionPlanChangedData Data { get; set; }
}

/// <summary>Payload for <see cref="SessionPlanChangedEvent"/>.</summary>
public partial class SessionPlanChangedData
{
    /// <summary>The operation performed on the plan.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; set; }

    /// <summary>Plan content (markdown).</summary>
    [JsonPropertyName("content")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Content { get; set; }

    /// <summary>Plan title.</summary>
    [JsonPropertyName("title")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; set; }

    /// <summary>Plan identifier.</summary>
    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }
}

// ── Mode Changes ─────────────────────────────────────────────────────────────

/// <summary>Emitted when the session mode changes (e.g., normal → plan → ask).</summary>
public partial class SessionModeChangedEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "session.mode_changed";

    /// <summary>The <c>session.mode_changed</c> event payload.</summary>
    [JsonPropertyName("data")] public required SessionModeChangedData Data { get; set; }
}

/// <summary>Payload for <see cref="SessionModeChangedEvent"/>.</summary>
public partial class SessionModeChangedData
{
    /// <summary>Previous mode identifier.</summary>
    [JsonPropertyName("previousMode")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PreviousMode { get; set; }

    /// <summary>New mode identifier.</summary>
    [JsonPropertyName("newMode")]
    public required string NewMode { get; set; }

    /// <summary>Display name of the new mode.</summary>
    [JsonPropertyName("modeName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ModeName { get; set; }
}

// ── Config Option Changes ────────────────────────────────────────────────────

/// <summary>Emitted when a session config option changes (e.g., model, temperature).</summary>
public partial class ConfigOptionUpdateEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "config.option_update";

    /// <summary>The <c>config.option_update</c> event payload.</summary>
    [JsonPropertyName("data")] public required ConfigOptionUpdateData Data { get; set; }
}

/// <summary>Payload for <see cref="ConfigOptionUpdateEvent"/>.</summary>
public partial class ConfigOptionUpdateData
{
    /// <summary>Config option identifier.</summary>
    [JsonPropertyName("configId")]
    public required string ConfigId { get; set; }

    /// <summary>New value for the config option.</summary>
    [JsonPropertyName("value")]
    public required string Value { get; set; }

    /// <summary>Display name of the config option.</summary>
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }
}

// ── Commands Changed ─────────────────────────────────────────────────────────

/// <summary>Emitted when the set of available commands changes.</summary>
public partial class CommandsChangedEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "commands.changed";

    /// <summary>The <c>commands.changed</c> event payload.</summary>
    [JsonPropertyName("data")] public required CommandsChangedData Data { get; set; }
}

/// <summary>Payload for <see cref="CommandsChangedEvent"/>.</summary>
public partial class CommandsChangedData
{
    /// <summary>The current list of available commands.</summary>
    [JsonPropertyName("commands")]
    public required CommandsChangedCommand[] Commands { get; set; }
}

/// <summary>A command entry in a <see cref="CommandsChangedData"/>.</summary>
public partial class CommandsChangedCommand
{
    /// <summary>Command name (e.g., "/commit").</summary>
    [JsonPropertyName("name")]
    public required string Name { get; set; }

    /// <summary>Human-readable description of the command.</summary>
    [JsonPropertyName("description")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }
}

// ── Session Info Update ──────────────────────────────────────────────────────

/// <summary>Emitted when session metadata changes.</summary>
public partial class SessionInfoEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "session.info";

    /// <summary>The <c>session.info</c> event payload.</summary>
    [JsonPropertyName("data")] public required SessionInfoData Data { get; set; }
}

/// <summary>Payload for <see cref="SessionInfoEvent"/>.</summary>
public partial class SessionInfoData
{
    /// <summary>The type of information (e.g., "status", "agent").</summary>
    [JsonPropertyName("infoType")]
    public required string InfoType { get; set; }

    /// <summary>Human-readable message.</summary>
    [JsonPropertyName("message")]
    public required string Message { get; set; }

    /// <summary>Optional URL for more information.</summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; set; }
}

// ── Session Title Changed ────────────────────────────────────────────────────

/// <summary>Emitted when the session title changes.</summary>
public partial class SessionTitleChangedEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "session.title_changed";

    /// <summary>The <c>session.title_changed</c> event payload.</summary>
    [JsonPropertyName("data")] public required SessionTitleChangedData Data { get; set; }
}

/// <summary>Payload for <see cref="SessionTitleChangedEvent"/>.</summary>
public partial class SessionTitleChangedData
{
    /// <summary>The new session title.</summary>
    [JsonPropertyName("title")]
    public required string Title { get; set; }
}

// ── Session Warning ──────────────────────────────────────────────────────────

/// <summary>Emitted when the agent reports a non-fatal warning.</summary>
public partial class SessionWarningEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "session.warning";

    /// <summary>The <c>session.warning</c> event payload.</summary>
    [JsonPropertyName("data")] public required SessionWarningData Data { get; set; }
}

/// <summary>Payload for <see cref="SessionWarningEvent"/>.</summary>
public partial class SessionWarningData
{
    /// <summary>Warning type identifier.</summary>
    [JsonPropertyName("warningType")]
    public required string WarningType { get; set; }

    /// <summary>Human-readable warning message.</summary>
    [JsonPropertyName("message")]
    public required string Message { get; set; }

    /// <summary>Optional URL for more information.</summary>
    [JsonPropertyName("url")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; set; }
}

// ── Capabilities Changed ─────────────────────────────────────────────────────

/// <summary>Emitted when host capabilities change.</summary>
public partial class CapabilitiesChangedEvent : SessionEvent
{
    /// <inheritdoc />
    [JsonIgnore] public override string Type => "capabilities.changed";

    /// <summary>The <c>capabilities.changed</c> event payload.</summary>
    [JsonPropertyName("data")] public required CapabilitiesChangedData Data { get; set; }
}

/// <summary>Payload for <see cref="CapabilitiesChangedEvent"/>.</summary>
public partial class CapabilitiesChangedData
{
    /// <summary>UI capabilities.</summary>
    [JsonPropertyName("ui")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CapabilitiesChangedUi? Ui { get; set; }
}

/// <summary>UI-specific capability flags.</summary>
public partial class CapabilitiesChangedUi
{
    /// <summary>Whether the host supports interactive elicitation dialogs.</summary>
    [JsonPropertyName("elicitation")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Elicitation { get; set; }
}
