using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

// ──────────────────────────────────────────────────────────────────
// Cursor.SDK MCP Bridge
// ──────────────────────────────────────────────────────────────────
// A minimal MCP stdio server that bridges tool calls from the Cursor
// CLI to the parent Cursor.SDK process via TCP IPC.
//
// Environment variables:
//   CURSOR_SDK_BRIDGE_PORT  — TCP port of the parent ToolBridgeServer
//   CURSOR_SDK_BRIDGE_TOOLS — JSON file path containing tool definitions
//
// MCP protocol: JSON-RPC 2.0 over stdin/stdout (newline-delimited)
// IPC protocol: NDJSON over TCP (see ToolBridgeIpc types)
// ──────────────────────────────────────────────────────────────────

var portStr = Environment.GetEnvironmentVariable("CURSOR_SDK_BRIDGE_PORT");
var toolsFile = Environment.GetEnvironmentVariable("CURSOR_SDK_BRIDGE_TOOLS");

if (string.IsNullOrEmpty(portStr) || !int.TryParse(portStr, out var ipcPort))
{
    await WriteError("CURSOR_SDK_BRIDGE_PORT not set or invalid");
    return 1;
}

// Load tool definitions from file
List<ToolDef> tools = [];
if (!string.IsNullOrEmpty(toolsFile) && File.Exists(toolsFile))
{
    var json = await File.ReadAllTextAsync(toolsFile);
    tools = JsonSerializer.Deserialize<List<ToolDef>>(json, JsonOpts.Instance) ?? [];
}

// Connect to the parent SDK process
TcpClient? ipcClient = null;
StreamReader? ipcReader = null;
StreamWriter? ipcWriter = null;

try
{
    ipcClient = new TcpClient();
    await ipcClient.ConnectAsync("127.0.0.1", ipcPort);
    var stream = ipcClient.GetStream();
    ipcReader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
    ipcWriter = new StreamWriter(stream, Encoding.UTF8, leaveOpen: true)
    {
        AutoFlush = true,
        NewLine = "\n",
    };
}
catch (Exception ex)
{
    await WriteError($"Failed to connect to SDK on port {ipcPort}: {ex.Message}");
    return 1;
}

// If no tools file was provided, fetch from the SDK via IPC
if (tools.Count == 0)
{
    await ipcWriter.WriteLineAsync("""{"type":"list_tools"}""");
    var response = await ipcReader.ReadLineAsync();
    if (response is not null)
    {
        var ipcResp = JsonSerializer.Deserialize<IpcToolListResponse>(response, JsonOpts.Instance);
        if (ipcResp?.Tools is not null)
        {
            tools = ipcResp.Tools;
        }
    }
}

// ── MCP stdio message loop ───────────────────────────────────────

await using var stdout = Console.OpenStandardOutput();
await using var stdoutWriter = new StreamWriter(stdout, Encoding.UTF8) { AutoFlush = true, NewLine = "\n" };

using var stdin = Console.OpenStandardInput();
using var stdinReader = new StreamReader(stdin, Encoding.UTF8);

while (true)
{
    var line = await stdinReader.ReadLineAsync();
    if (line is null) break; // stdin closed
    if (string.IsNullOrWhiteSpace(line)) continue;

    JsonRpcRequest? rpcRequest;
    try
    {
        rpcRequest = JsonSerializer.Deserialize<JsonRpcRequest>(line, JsonOpts.Instance);
    }
    catch
    {
        continue; // ignore malformed messages
    }

    if (rpcRequest is null) continue;

    var rpcResponse = await HandleRpcRequest(rpcRequest, tools, ipcReader, ipcWriter);
    if (rpcResponse is not null)
    {
        var json = JsonSerializer.Serialize(rpcResponse, JsonOpts.Instance);
        await stdoutWriter.WriteLineAsync(json);
    }
}

ipcClient?.Close();
return 0;

// ── Handlers ─────────────────────────────────────────────────────

static async Task<JsonRpcResponse?> HandleRpcRequest(
    JsonRpcRequest request,
    List<ToolDef> tools,
    StreamReader ipcReader,
    StreamWriter ipcWriter)
{
    // Notifications (no id) don't get responses
    if (request.Id is null && request.Method is "notifications/initialized" or "notifications/cancelled")
        return null;

    return request.Method switch
    {
        "initialize" => HandleInitialize(request),
        "tools/list" => HandleToolsList(request, tools),
        "tools/call" => await HandleToolsCall(request, ipcReader, ipcWriter),
        "ping" => new JsonRpcResponse
        {
            Id = request.Id,
            Result = JsonSerializer.SerializeToElement(new { }, JsonOpts.Instance),
        },
        _ => new JsonRpcResponse
        {
            Id = request.Id,
            Error = new JsonRpcError { Code = -32601, Message = $"Method not found: {request.Method}" },
        },
    };
}

static JsonRpcResponse HandleInitialize(JsonRpcRequest request)
{
    var result = new
    {
        protocolVersion = "2024-11-05",
        capabilities = new
        {
            tools = new { listChanged = false },
        },
        serverInfo = new
        {
            name = "cursor-sdk-tools",
            version = "0.1.0",
        },
    };

    return new JsonRpcResponse
    {
        Id = request.Id,
        Result = JsonSerializer.SerializeToElement(result, JsonOpts.Instance),
    };
}

static JsonRpcResponse HandleToolsList(JsonRpcRequest request, List<ToolDef> tools)
{
    var mcpTools = tools.Select(t => new
    {
        name = t.Name,
        description = t.Description,
        inputSchema = t.InputSchema,
    }).ToList();

    var result = new { tools = mcpTools };

    return new JsonRpcResponse
    {
        Id = request.Id,
        Result = JsonSerializer.SerializeToElement(result, JsonOpts.Instance),
    };
}

static async Task<JsonRpcResponse> HandleToolsCall(
    JsonRpcRequest request,
    StreamReader ipcReader,
    StreamWriter ipcWriter)
{
    // Extract tool name and arguments from params
    string toolName = "";
    JsonElement? arguments = null;

    if (request.Params is { } paramsEl && paramsEl.ValueKind == JsonValueKind.Object)
    {
        if (paramsEl.TryGetProperty("name", out var nameProp))
            toolName = nameProp.GetString() ?? "";
        if (paramsEl.TryGetProperty("arguments", out var argsProp))
            arguments = argsProp;
    }

    var callId = Guid.NewGuid().ToString("N");

    // Forward to SDK via IPC
    var ipcRequest = new
    {
        type = "tool_call",
        callId,
        toolName,
        arguments,
    };

    var ipcJson = JsonSerializer.Serialize(ipcRequest, JsonOpts.Instance);
    await ipcWriter.WriteLineAsync(ipcJson);

    // Wait for result from SDK
    var responseLine = await ipcReader.ReadLineAsync();
    if (responseLine is null)
    {
        return new JsonRpcResponse
        {
            Id = request.Id,
            Error = new JsonRpcError { Code = -32603, Message = "IPC connection lost" },
        };
    }

    var ipcResp = JsonSerializer.Deserialize<IpcToolResult>(responseLine, JsonOpts.Instance);

    if (ipcResp?.Error is not null)
    {
        var errorResult = new
        {
            content = new[]
            {
                new { type = "text", text = $"Error: {ipcResp.Error}" },
            },
            isError = true,
        };

        return new JsonRpcResponse
        {
            Id = request.Id,
            Result = JsonSerializer.SerializeToElement(errorResult, JsonOpts.Instance),
        };
    }

    var successResult = new
    {
        content = new[]
        {
            new { type = "text", text = ipcResp?.Result ?? "null" },
        },
    };

    return new JsonRpcResponse
    {
        Id = request.Id,
        Result = JsonSerializer.SerializeToElement(successResult, JsonOpts.Instance),
    };
}

static async Task WriteError(string message)
{
    await Console.Error.WriteLineAsync($"[cursor-sdk-mcp-bridge] {message}");
}

// ── JSON-RPC types ───────────────────────────────────────────────

sealed class JsonRpcRequest
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }

    [JsonPropertyName("method")]
    public string Method { get; set; } = string.Empty;

    [JsonPropertyName("params")]
    public JsonElement? Params { get; set; }
}

sealed class JsonRpcResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonElement? Result { get; set; }

    [JsonPropertyName("error")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonRpcError? Error { get; set; }
}

sealed class JsonRpcError
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

// ── IPC types (mirrors SDK's ToolBridgeIpc) ──────────────────────

sealed class ToolDef
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("inputSchema")]
    public JsonElement? InputSchema { get; set; }
}

sealed class IpcToolListResponse
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("tools")]
    public List<ToolDef>? Tools { get; set; }
}

sealed class IpcToolResult
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    [JsonPropertyName("callId")]
    public string? CallId { get; set; }

    [JsonPropertyName("result")]
    public string? Result { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

// ── JSON options ─────────────────────────────────────────────────

static class JsonOpts
{
    public static readonly JsonSerializerOptions Instance = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };
}
