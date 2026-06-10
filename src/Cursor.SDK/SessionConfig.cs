using Microsoft.Extensions.AI;

namespace Cursor.SDK;

/// <summary>Configuration for creating a new <see cref="CursorSession"/>.</summary>
public class SessionConfig
{
    /// <summary>Optional session ID. A UUID is auto-generated if not provided.</summary>
    public string? SessionId { get; set; }

    /// <summary>Model identifier (e.g., "claude-sonnet-4", "claude-opus-4"). Defaults to the CLI's default model.</summary>
    public string? Model { get; set; }

    /// <summary>Whether to enable streaming response chunks via <see cref="AssistantMessageDeltaEvent"/>. Default: true.</summary>
    public bool Streaming { get; set; } = true;

    /// <summary>
    /// Working directory for this session. Falls back to <see cref="CursorClientOptions.Cwd"/>,
    /// then the process working directory.
    /// </summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Custom C# tool functions that the AI can invoke mid-generation.</summary>
    public List<AIFunction>? Tools { get; set; }

    /// <summary>
    /// Maximum time a custom tool invocation may run before it is aborted with an error.
    /// Default: 120 seconds.
    /// </summary>
    public TimeSpan? ToolInvocationTimeout { get; set; }

    /// <summary>System message customization.</summary>
    public SystemMessageConfig? SystemMessage { get; set; }

    /// <summary>Infinite sessions / context compaction configuration.</summary>
    public InfiniteSessionConfig? InfiniteSessions { get; set; }

    /// <summary>Reasoning effort level for the model (e.g. "low", "medium", "high", "xhigh"). Null uses the model default.</summary>
    public string? ReasoningEffort { get; set; }

    /// <summary>
    /// MCP server definitions keyed by server name.
    /// Values can be <see cref="McpLocalServerConfig"/> or <see cref="McpRemoteServerConfig"/>.
    /// </summary>
    public Dictionary<string, object>? McpServers { get; set; }

    /// <summary>
    /// Event handler registered before session creation completes, so it observes the
    /// synthesized <see cref="SessionStartEvent"/> and all subsequent events.
    /// </summary>
    public Action<SessionEvent>? OnEvent { get; set; }

    /// <summary>Lifecycle hooks (pre/post tool use, prompt rewrite, session start/end, errors).</summary>
    public SessionHooks? Hooks { get; set; }

    /// <summary>
    /// <b>Required.</b> Handler called before each tool execution to approve or deny it.
    /// Use <see cref="PermissionHandler.ApproveAll"/> to allow everything.
    /// </summary>
    public PermissionRequestHandler? OnPermissionRequest { get; set; }

    /// <summary>Handler called when the AI requests structured user input (elicitation).</summary>
    public ElicitationHandler? OnElicitationRequest { get; set; }

    /// <summary>Handler called when the AI asks the user a question via <c>ask_user</c>.</summary>
    public UserInputHandler? OnUserInputRequest { get; set; }

    public SessionConfig() { }

    protected SessionConfig(SessionConfig other)
    {
        ArgumentNullException.ThrowIfNull(other);
        SessionId = other.SessionId;
        Model = other.Model;
        Streaming = other.Streaming;
        WorkingDirectory = other.WorkingDirectory;
        Tools = other.Tools is null ? null : [.. other.Tools];
        ToolInvocationTimeout = other.ToolInvocationTimeout;
        SystemMessage = other.SystemMessage;
        InfiniteSessions = other.InfiniteSessions;
        ReasoningEffort = other.ReasoningEffort;
        McpServers = other.McpServers is null ? null : new Dictionary<string, object>(other.McpServers);
        OnEvent = other.OnEvent;
        Hooks = other.Hooks;
        OnPermissionRequest = other.OnPermissionRequest;
        OnElicitationRequest = other.OnElicitationRequest;
        OnUserInputRequest = other.OnUserInputRequest;
    }

    public virtual SessionConfig Clone() => new(this);
}

/// <summary>Configuration for resuming an existing <see cref="CursorSession"/>.</summary>
public class ResumeSessionConfig
{
    /// <summary>Updated tool set for the resumed session.</summary>
    public List<AIFunction>? Tools { get; set; }

    /// <summary>Maximum time a custom tool invocation may run. Default: 120 seconds.</summary>
    public TimeSpan? ToolInvocationTimeout { get; set; }

    /// <summary>Working directory for the resumed session.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Updated MCP server definitions.</summary>
    public Dictionary<string, object>? McpServers { get; set; }

    /// <summary>Event handler registered before session resumption completes.</summary>
    public Action<SessionEvent>? OnEvent { get; set; }

    /// <summary>Lifecycle hooks for the resumed session.</summary>
    public SessionHooks? Hooks { get; set; }

    /// <summary><b>Required.</b> Permission handler for the resumed session.</summary>
    public PermissionRequestHandler? OnPermissionRequest { get; set; }

    /// <summary>Elicitation handler for the resumed session.</summary>
    public ElicitationHandler? OnElicitationRequest { get; set; }

    /// <summary>User input handler for the resumed session.</summary>
    public UserInputHandler? OnUserInputRequest { get; set; }

    public ResumeSessionConfig() { }

    protected ResumeSessionConfig(ResumeSessionConfig other)
    {
        ArgumentNullException.ThrowIfNull(other);
        Tools = other.Tools is null ? null : [.. other.Tools];
        ToolInvocationTimeout = other.ToolInvocationTimeout;
        WorkingDirectory = other.WorkingDirectory;
        McpServers = other.McpServers is null ? null : new Dictionary<string, object>(other.McpServers);
        OnEvent = other.OnEvent;
        Hooks = other.Hooks;
        OnPermissionRequest = other.OnPermissionRequest;
        OnElicitationRequest = other.OnElicitationRequest;
        OnUserInputRequest = other.OnUserInputRequest;
    }

    public virtual ResumeSessionConfig Clone() => new(this);
}
