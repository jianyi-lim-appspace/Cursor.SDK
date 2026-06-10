using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cursor.SDK.Acp;

// ────────────────────────────────────────────────────────────────────────────
// Agent Client Protocol (ACP) types — JSON-RPC 2.0 over stdio
// Spec: https://github.com/agentclientprotocol/agent-client-protocol
// Protocol version: 1
// ────────────────────────────────────────────────────────────────────────────

// ── JSON-RPC envelope ────────────────────────────────────────────────────────

internal sealed class JsonRpcRequest
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? Params { get; set; }
}

internal sealed class JsonRpcResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public long Id { get; set; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Result { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonRpcError? Error { get; set; }
}

internal sealed class JsonRpcNotification
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Params { get; set; }
}

internal sealed class JsonRpcError
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Data { get; set; }
}

/// <summary>
/// Raw JSON-RPC message from the wire. Could be a response (has "id" + "result"/"error"),
/// a notification (has "method" but no "id"), or an incoming request (has "id" + "method").
/// </summary>
internal sealed class JsonRpcMessage
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Id { get; set; }

    [JsonPropertyName("method")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Method { get; set; }

    [JsonPropertyName("params")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Params { get; set; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Result { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonRpcError? Error { get; set; }

    public bool IsResponse => Id.HasValue && Method is null;
    public bool IsNotification => !Id.HasValue && Method is not null;
    public bool IsRequest => Id.HasValue && Method is not null;
}

// ── initialize ───────────────────────────────────────────────────────────────

internal sealed class InitializeParams
{
    [JsonPropertyName("protocolVersion")]
    public int ProtocolVersion { get; set; } = 1;

    [JsonPropertyName("clientInfo")]
    public required ClientInfo ClientInfo { get; set; }

    [JsonPropertyName("capabilities")]
    public ClientCapabilities Capabilities { get; set; } = new();
}

internal sealed class ClientInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Cursor.SDK";

    [JsonPropertyName("version")]
    public string Version { get; set; } = "0.1.0";
}

internal sealed class ClientCapabilities
{
    // Declare capabilities as the SDK adds support for agent→client methods
    // e.g. fs.readTextFile, fs.writeTextFile, terminal
}

internal sealed class InitializeResult
{
    [JsonPropertyName("protocolVersion")]
    public int ProtocolVersion { get; set; }

    [JsonPropertyName("agentCapabilities")]
    public AgentCapabilities? AgentCapabilities { get; set; }

    [JsonPropertyName("authMethods")]
    public List<AuthMethod>? AuthMethods { get; set; }
}

internal sealed class AgentCapabilities
{
    [JsonPropertyName("loadSession")]
    public bool LoadSession { get; set; }

    [JsonPropertyName("mcpCapabilities")]
    public McpCapabilities? McpCapabilities { get; set; }

    [JsonPropertyName("promptCapabilities")]
    public PromptCapabilities? PromptCapabilities { get; set; }
}

internal sealed class McpCapabilities
{
    [JsonPropertyName("http")]
    public bool Http { get; set; }

    [JsonPropertyName("sse")]
    public bool Sse { get; set; }
}

internal sealed class PromptCapabilities
{
    [JsonPropertyName("audio")]
    public bool Audio { get; set; }

    [JsonPropertyName("embeddedContext")]
    public bool EmbeddedContext { get; set; }

    [JsonPropertyName("image")]
    public bool Image { get; set; }
}

internal sealed class AuthMethod
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

// ── authenticate ─────────────────────────────────────────────────────────────

internal sealed class AuthenticateParams
{
    [JsonPropertyName("methodId")]
    public string MethodId { get; set; } = string.Empty;
}

// ── session/new ──────────────────────────────────────────────────────────────

internal sealed class SessionNewParams
{
    [JsonPropertyName("cwd")]
    public string Cwd { get; set; } = string.Empty;

    [JsonPropertyName("mcpServers")]
    public List<AcpMcpServerConfig> McpServers { get; set; } = [];

    [JsonPropertyName("systemMessage")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SystemMessageConfig? SystemMessage { get; set; }

    [JsonPropertyName("infiniteSessions")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InfiniteSessionConfig? InfiniteSessions { get; set; }
}

/// <summary>
/// MCP server config — flat structure matching Cursor CLI expectations.
/// The <c>type</c> discriminator sits alongside transport-specific fields.
/// All variants require <c>name</c>. Headers/env are string arrays.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(AcpMcpStdioServerConfig), "stdio")]
[JsonDerivedType(typeof(AcpMcpHttpServerConfig), "http")]
[JsonDerivedType(typeof(AcpMcpSseServerConfig), "sse")]
internal abstract class AcpMcpServerConfig
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;
}

internal sealed class AcpMcpStdioServerConfig : AcpMcpServerConfig
{
    [JsonPropertyName("command")]
    public string Command { get; set; } = string.Empty;

    [JsonPropertyName("args")]
    public List<string> Args { get; set; } = [];

    /// <summary>Environment variables as <c>["KEY=VALUE", ...]</c> strings.</summary>
    [JsonPropertyName("env")]
    public List<string> Env { get; set; } = [];
}

internal sealed class AcpMcpHttpServerConfig : AcpMcpServerConfig
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>HTTP headers as <c>["Name: Value", ...]</c> strings.</summary>
    [JsonPropertyName("headers")]
    public List<string> Headers { get; set; } = [];
}

internal sealed class AcpMcpSseServerConfig : AcpMcpServerConfig
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    [JsonPropertyName("headers")]
    public List<string> Headers { get; set; } = [];
}

internal sealed class SessionNewResult
{
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("modes")]
    public SessionModes? Modes { get; set; }

    [JsonPropertyName("models")]
    public SessionModels? Models { get; set; }

    [JsonPropertyName("configOptions")]
    public List<ConfigOption>? ConfigOptions { get; set; }
}

internal sealed class SessionModes
{
    [JsonPropertyName("currentModeId")]
    public string CurrentModeId { get; set; } = string.Empty;

    [JsonPropertyName("availableModes")]
    public List<SessionMode> AvailableModes { get; set; } = [];
}

internal sealed class SessionMode
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;
}

internal sealed class SessionModels
{
    [JsonPropertyName("currentModelId")]
    public string CurrentModelId { get; set; } = string.Empty;

    [JsonPropertyName("availableModels")]
    public List<SessionModel> AvailableModels { get; set; } = [];
}

internal sealed class SessionModel
{
    [JsonPropertyName("modelId")]
    public string ModelId { get; set; } = string.Empty;

    /// <summary>
    /// Display name from the agent. JSON may send <c>null</c>; System.Text.Json assigns
    /// <see langword="null"/> to the setter, so we normalize on read to non-null.
    /// </summary>
    [JsonPropertyName("name")]
    public string Name
    {
        get => _name ?? string.Empty;
        set => _name = value;
    }

    private string? _name;
}

internal sealed class ConfigOption
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("currentValue")]
    public string CurrentValue { get; set; } = string.Empty;
}

// ── session/load ─────────────────────────────────────────────────────────────

internal sealed class SessionLoadParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }

    [JsonPropertyName("cwd")]
    public string Cwd { get; set; } = string.Empty;

    [JsonPropertyName("mcpServers")]
    public List<AcpMcpServerConfig> McpServers { get; set; } = [];
}

// ── session/getMessages ──────────────────────────────────────────────────────

internal sealed class SessionGetMessagesParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }
}

internal sealed class SessionGetMessagesResult
{
    [JsonPropertyName("events")]
    public List<JsonElement> Events { get; set; } = [];
}

// ── session/prompt ───────────────────────────────────────────────────────────

internal sealed class SessionPromptParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }

    [JsonPropertyName("prompt")]
    public required List<ContentBlock> Prompt { get; set; }
}

internal sealed class ContentBlock
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "text";

    [JsonPropertyName("text")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Text { get; set; }

    /// <summary>MIME type for image blocks (e.g. "image/png").</summary>
    [JsonPropertyName("mimeType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? MimeType { get; set; }

    /// <summary>Base64-encoded payload for image blocks.</summary>
    [JsonPropertyName("data")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Data { get; set; }

    [JsonPropertyName("uri")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Uri { get; set; }
}

internal sealed class SessionPromptResult
{
    [JsonPropertyName("stopReason")]
    public string StopReason { get; set; } = string.Empty;
}

// ── session/cancel ───────────────────────────────────────────────────────────

internal sealed class SessionCancelParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }
}

// ── session/set_config_option ────────────────────────────────────────────────

internal sealed class SessionSetConfigOptionParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }

    [JsonPropertyName("configId")]
    public required string OptionId { get; set; }

    [JsonPropertyName("value")]
    public required string Value { get; set; }
}

// ── session/usage/getMetrics ─────────────────────────────────────────────────

internal sealed class SessionUsageGetMetricsParams
{
    [JsonPropertyName("sessionId")]
    public required string SessionId { get; set; }
}

// ── session/update (notification: agent → client) ────────────────────────────

internal sealed class SessionUpdateParams
{
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("update")]
    public JsonElement Update { get; set; }
}

/// <summary>Discriminator values for <c>sessionUpdate</c> field in update notifications.</summary>
internal static class SessionUpdateKind
{
    public const string AgentMessageChunk = "agent_message_chunk";
    public const string UserMessageChunk = "user_message_chunk";
    public const string ToolCall = "tool_call";
    public const string ToolCallUpdate = "tool_call_update";
    public const string Plan = "plan";
    public const string AvailableCommandsUpdate = "available_commands_update";
    public const string CurrentModeUpdate = "current_mode_update";
    public const string ConfigOptionUpdate = "config_option_update";
    public const string SessionInfoUpdate = "session_info_update";
}

// ── session/request_permission (request: agent → client) ─────────────────────

internal sealed class PermissionRequestParams
{
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; } = string.Empty;

    [JsonPropertyName("toolCall")]
    public AcpToolCallInfo? ToolCall { get; set; }

    [JsonPropertyName("options")]
    public List<PermissionOption> Options { get; set; } = [];
}

internal sealed class AcpToolCallInfo
{
    [JsonPropertyName("toolCallId")]
    public string ToolCallId { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;
}

internal sealed class PermissionOption
{
    [JsonPropertyName("optionId")]
    public string OptionId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;
}

internal sealed class PermissionOutcomeResult
{
    [JsonPropertyName("outcome")]
    public required PermissionOutcome Outcome { get; set; }
}

internal sealed class PermissionOutcome
{
    [JsonPropertyName("outcome")]
    public string OutcomeKind { get; set; } = "selected";

    [JsonPropertyName("optionId")]
    public string OptionId { get; set; } = string.Empty;
}
