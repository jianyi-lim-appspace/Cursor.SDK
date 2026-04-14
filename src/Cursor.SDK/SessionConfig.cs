using Microsoft.Extensions.AI;

namespace Cursor.SDK;

/// <summary>Configuration for creating a new <see cref="CursorSession"/>.</summary>
public sealed class SessionConfig
{
    /// <summary>Optional session ID. A UUID is auto-generated if not provided.</summary>
    public string? SessionId { get; set; }

    /// <summary>Model identifier (e.g., "claude-sonnet-4", "claude-opus-4"). Defaults to the CLI's default model.</summary>
    public string? Model { get; set; }

    /// <summary>Whether to enable streaming response chunks via <see cref="AssistantMessageDeltaEvent"/>. Default: true.</summary>
    public bool Streaming { get; set; } = true;

    /// <summary>Custom C# tool functions that the AI can invoke mid-generation.</summary>
    public List<AIFunction>? Tools { get; set; }

    /// <summary>System message customization.</summary>
    public SystemMessageConfig? SystemMessage { get; set; }

    /// <summary>Infinite sessions / context compaction configuration.</summary>
    public InfiniteSessionConfig? InfiniteSessions { get; set; }

    /// <summary>
    /// MCP server definitions keyed by server name.
    /// Values can be <see cref="McpLocalServerConfig"/> or <see cref="McpRemoteServerConfig"/>.
    /// </summary>
    public Dictionary<string, object>? McpServers { get; set; }

    /// <summary>
    /// <b>Required.</b> Handler called before each tool execution to approve or deny it.
    /// Use <see cref="PermissionHandler.ApproveAll"/> to allow everything.
    /// </summary>
    public PermissionRequestHandler? OnPermissionRequest { get; set; }

    /// <summary>Handler called when the AI requests structured user input (elicitation).</summary>
    public ElicitationHandler? OnElicitationRequest { get; set; }

    /// <summary>Handler called when the AI asks the user a question via <c>ask_user</c>.</summary>
    public UserInputHandler? OnUserInputRequest { get; set; }
}

/// <summary>Configuration for resuming an existing <see cref="CursorSession"/>.</summary>
public sealed class ResumeSessionConfig
{
    /// <summary>Updated tool set for the resumed session.</summary>
    public List<AIFunction>? Tools { get; set; }

    /// <summary>Updated MCP server definitions.</summary>
    public Dictionary<string, object>? McpServers { get; set; }

    /// <summary><b>Required.</b> Permission handler for the resumed session.</summary>
    public PermissionRequestHandler? OnPermissionRequest { get; set; }

    /// <summary>Elicitation handler for the resumed session.</summary>
    public ElicitationHandler? OnElicitationRequest { get; set; }

    /// <summary>User input handler for the resumed session.</summary>
    public UserInputHandler? OnUserInputRequest { get; set; }
}
