using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK.Tools;

/// <summary>
/// A lightweight in-process HTTP server that implements the MCP (Model Context Protocol)
/// Streamable HTTP transport. Exposes <see cref="AIFunction"/> instances as MCP tools
/// that the Cursor CLI can discover and invoke.
/// </summary>
/// <remarks>
/// <para>
/// This eliminates the need for a separate McpBridge process. The SDK hosts the MCP
/// server directly, and the Cursor CLI connects to it via HTTP during tool execution.
/// </para>
/// <para>
/// Protocol: MCP over Streamable HTTP — the client sends JSON-RPC 2.0 POST requests
/// and receives JSON-RPC responses. No SSE streaming is required for tool execution.
/// </para>
/// </remarks>
internal sealed class InProcessMcpServer : IAsyncDisposable
{
    private readonly Dictionary<string, AIFunction> _tools;
    private readonly ILogger _logger;
    private readonly TimeSpan _invocationTimeout;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Raised when a tool starts executing. Provides the real tool name and arguments
    /// so the session can enrich ACP events that only show "MCP: tool".
    /// </summary>
    public event Action<ToolCallInfo>? OnToolCallStarted;

    /// <summary>
    /// Raised when a tool finishes executing. Provides the result or error.
    /// </summary>
    public event Action<ToolCallInfo>? OnToolCallCompleted;

    /// <summary>The base URL the server is listening on (e.g. <c>http://127.0.0.1:12345/</c>).</summary>
    public string? BaseUrl { get; private set; }

    /// <summary>The port the server is listening on.</summary>
    public int Port { get; private set; }

    public InProcessMcpServer(IEnumerable<AIFunction> tools, ILogger logger, TimeSpan? invocationTimeout = null)
    {
        _tools = tools.ToDictionary(t => t.Name);
        _logger = logger;
        _invocationTimeout = invocationTimeout ?? TimeSpan.FromSeconds(120);
    }

    /// <summary>Starts the HTTP MCP server on a random available port.</summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        // Find a free port by binding to port 0
        var tempListener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        tempListener.Start();
        Port = ((IPEndPoint)tempListener.LocalEndpoint).Port;
        tempListener.Stop();

        BaseUrl = $"http://127.0.0.1:{Port}/";

        _listener = new HttpListener();
        _listener.Prefixes.Add(BaseUrl);
        _listener.Start();

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptTask = AcceptLoopAsync(_cts.Token);

        _logger.LogDebug("In-process MCP server started on {Url} with {Count} tools",
            BaseUrl, _tools.Count);

        return Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var context = await _listener!.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
                _ = HandleRequestAsync(context);
            }
            catch (OperationCanceledException) { break; }
            catch (HttpListenerException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "MCP server accept error");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context)
    {
        try
        {
            var request = context.Request;
            var response = context.Response;

            // Only accept POST with JSON body
            if (request.HttpMethod != "POST" || request.ContentType?.Contains("json") != true)
            {
                response.StatusCode = 405;
                response.Close();
                return;
            }

            // Read the JSON-RPC request body
            string body;
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
            {
                body = await reader.ReadToEndAsync().ConfigureAwait(false);
            }

            _logger.LogDebug("MCP ← {Body}", body);

            // Parse and handle JSON-RPC
            var rpcRequest = JsonSerializer.Deserialize<McpJsonRpcRequest>(body, JsonOptions);
            var rpcResponse = rpcRequest is not null
                ? await HandleRpcAsync(rpcRequest).ConfigureAwait(false)
                : new McpJsonRpcResponse
                {
                    Id = null,
                    Error = new McpJsonRpcError { Code = -32700, Message = "Parse error" },
                };

            // Write the JSON-RPC response
            var responseJson = JsonSerializer.Serialize(rpcResponse, JsonOptions);
            _logger.LogDebug("MCP → {Body}", responseJson);

            var responseBytes = Encoding.UTF8.GetBytes(responseJson);
            response.ContentType = "application/json";
            response.ContentLength64 = responseBytes.Length;
            await response.OutputStream.WriteAsync(responseBytes).ConfigureAwait(false);
            response.Close();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "MCP server request error");
            try { context.Response.Close(); } catch { }
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // JSON-RPC handlers
    // ────────────────────────────────────────────────────────────────────────

    private async Task<McpJsonRpcResponse> HandleRpcAsync(McpJsonRpcRequest request)
    {
        return request.Method switch
        {
            "initialize" => HandleInitialize(request),
            "notifications/initialized" => new McpJsonRpcResponse { Id = request.Id },
            "tools/list" => HandleToolsList(request),
            "tools/call" => await HandleToolsCall(request).ConfigureAwait(false),
            "ping" => new McpJsonRpcResponse
            {
                Id = request.Id,
                Result = JsonSerializer.SerializeToElement(new { }, JsonOptions),
            },
            _ => new McpJsonRpcResponse
            {
                Id = request.Id,
                Error = new McpJsonRpcError { Code = -32601, Message = $"Method not found: {request.Method}" },
            },
        };
    }

    private McpJsonRpcResponse HandleInitialize(McpJsonRpcRequest request)
    {
        var result = new
        {
            protocolVersion = "2024-11-05",
            capabilities = new { tools = new { listChanged = false } },
            serverInfo = new { name = "cursor-sdk-tools", version = "0.1.0" },
        };

        return new McpJsonRpcResponse
        {
            Id = request.Id,
            Result = JsonSerializer.SerializeToElement(result, JsonOptions),
        };
    }

    private McpJsonRpcResponse HandleToolsList(McpJsonRpcRequest request)
    {
        var mcpTools = _tools.Values.Select(tool =>
        {
            var schema = tool.JsonSchema;
            if (schema.ValueKind == JsonValueKind.Undefined)
                schema = JsonSerializer.Deserialize<JsonElement>("""{"type":"object","properties":{}}""");

            return new
            {
                name = tool.Name,
                description = tool.Description ?? string.Empty,
                inputSchema = schema,
            };
        }).ToList();

        return new McpJsonRpcResponse
        {
            Id = request.Id,
            Result = JsonSerializer.SerializeToElement(new { tools = mcpTools }, JsonOptions),
        };
    }

    private async Task<McpJsonRpcResponse> HandleToolsCall(McpJsonRpcRequest request)
    {
        // Extract tool name and arguments from params
        string toolName = "";
        JsonElement? arguments = null;

        if (request.Params is { } p && p.ValueKind == JsonValueKind.Object)
        {
            if (p.TryGetProperty("name", out var nameProp))
                toolName = nameProp.GetString() ?? "";
            if (p.TryGetProperty("arguments", out var argsProp))
                arguments = argsProp;
        }

        if (!_tools.TryGetValue(toolName, out var tool))
        {
            var errorContent = new
            {
                content = new[] { new { type = "text", text = $"Unknown tool: {toolName}" } },
                isError = true,
            };
            return new McpJsonRpcResponse
            {
                Id = request.Id,
                Result = JsonSerializer.SerializeToElement(errorContent, JsonOptions),
            };
        }

        // Notify: tool execution starting (with real name)
        OnToolCallStarted?.Invoke(new ToolCallInfo
        {
            ToolName = toolName,
            Arguments = arguments,
        });

        try
        {
            var args = new AIFunctionArguments();
            if (arguments is { } argsEl && argsEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in argsEl.EnumerateObject())
                    args[prop.Name] = prop.Value;
            }

            object? result;
            try
            {
                result = await tool.InvokeAsync(args).AsTask()
                    .WaitAsync(_invocationTimeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(
                    $"Tool '{toolName}' invocation timed out after {_invocationTimeout.TotalSeconds:0}s");
            }

            var resultText = result switch
            {
                null => "null",
                string s => s,
                JsonElement je => je.GetRawText(),
                _ => JsonSerializer.Serialize(result),
            };

            // Notify: tool execution completed
            OnToolCallCompleted?.Invoke(new ToolCallInfo
            {
                ToolName = toolName,
                Arguments = arguments,
                Success = true,
                ResultText = resultText,
            });

            var successContent = new
            {
                content = new[] { new { type = "text", text = resultText } },
            };

            return new McpJsonRpcResponse
            {
                Id = request.Id,
                Result = JsonSerializer.SerializeToElement(successContent, JsonOptions),
            };
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Tool {ToolName} execution failed", toolName);

            // Notify: tool execution failed
            OnToolCallCompleted?.Invoke(new ToolCallInfo
            {
                ToolName = toolName,
                Arguments = arguments,
                Success = false,
                ErrorMessage = ex.Message,
            });

            var errorContent = new
            {
                content = new[] { new { type = "text", text = $"Error: {ex.Message}" } },
                isError = true,
            };
            return new McpJsonRpcResponse
            {
                Id = request.Id,
                Result = JsonSerializer.SerializeToElement(errorContent, JsonOptions),
            };
        }
    }

    /// <summary>Info about an MCP tool call, used to enrich ACP events.</summary>
    internal sealed class ToolCallInfo
    {
        public required string ToolName { get; init; }
        public JsonElement? Arguments { get; init; }
        public bool Success { get; init; }
        public string? ResultText { get; init; }
        public string? ErrorMessage { get; init; }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Disposal
    // ────────────────────────────────────────────────────────────────────────

    public async ValueTask DisposeAsync()
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            _cts.Dispose();
        }

        _listener?.Stop();
        _listener?.Close();

        if (_acceptTask is not null)
        {
            try { await _acceptTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Internal JSON-RPC types (minimal, self-contained)
    // ────────────────────────────────────────────────────────────────────────

    private sealed class McpJsonRpcRequest
    {
        [JsonPropertyName("jsonrpc")] public string JsonRpc { get; set; } = "2.0";
        [JsonPropertyName("id")] public JsonElement? Id { get; set; }
        [JsonPropertyName("method")] public string Method { get; set; } = "";
        [JsonPropertyName("params")] public JsonElement? Params { get; set; }
    }

    private sealed class McpJsonRpcResponse
    {
        [JsonPropertyName("jsonrpc")] public string JsonRpc { get; set; } = "2.0";
        [JsonPropertyName("id")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? Id { get; set; }
        [JsonPropertyName("result")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public JsonElement? Result { get; set; }
        [JsonPropertyName("error")][JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public McpJsonRpcError? Error { get; set; }
    }

    private sealed class McpJsonRpcError
    {
        [JsonPropertyName("code")] public int Code { get; set; }
        [JsonPropertyName("message")] public string Message { get; set; } = "";
    }
}
