using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK.Acp;

/// <summary>
/// Bidirectional JSON-RPC 2.0 transport over stdio (newline-delimited).
/// Handles sending requests (with auto-incrementing IDs), receiving responses,
/// and dispatching incoming notifications and agent→client requests.
/// </summary>
internal sealed class AcpTransport : IAsyncDisposable
{
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private long _nextId;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonRpcMessage>> _pendingRequests = new();

    private CancellationTokenSource? _readCts;
    private Task? _readTask;

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// Raised when the agent sends a notification (e.g. <c>session/update</c>).
    /// </summary>
    public event Action<JsonRpcMessage>? OnNotification;

    /// <summary>
    /// Raised when the agent sends a request (e.g. <c>session/request_permission</c>).
    /// The handler must return a JSON-serializable result or throw.
    /// </summary>
    public event Func<JsonRpcMessage, Task<object?>>? OnRequest;

    public AcpTransport(StreamReader reader, StreamWriter writer, ILogger logger)
    {
        _reader = reader;
        _writer = writer;
        _logger = logger;
    }

    /// <summary>Starts the background read loop that dispatches incoming messages.</summary>
    public void StartReading(CancellationToken cancellationToken = default)
    {
        _readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _readTask = ReadLoopAsync(_readCts.Token);
    }

    /// <summary>
    /// Sends a JSON-RPC request and waits for the corresponding response.
    /// </summary>
    public async Task<JsonElement> SendRequestAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        var request = new JsonRpcRequest
        {
            Id = id,
            Method = method,
            Params = parameters,
        };

        var tcs = new TaskCompletionSource<JsonRpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingRequests[id] = tcs;

        try
        {
            var json = JsonSerializer.Serialize(request, JsonOptions);
            _logger.LogDebug("ACP → {Method} (id={Id}): {Json}", method, id, json);
            await WriteLineAsync(json, cancellationToken).ConfigureAwait(false);

            var response = await tcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

            if (response.Error is { } error)
            {
                var dataText = error.Data?.GetRawText();
                var fullMessage = string.IsNullOrEmpty(dataText)
                    ? error.Message
                    : $"{error.Message} — {dataText}";
                _logger.LogWarning("ACP error on {Method}: {Message}", method, fullMessage);
                throw new AcpException(error.Code, fullMessage, dataText);
            }

            return response.Result ?? default;
        }
        finally
        {
            _pendingRequests.TryRemove(id, out _);
        }
    }

    /// <summary>Sends a JSON-RPC request and deserializes the result.</summary>
    public async Task<T> SendRequestAsync<T>(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var result = await SendRequestAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        if (result.ValueKind == JsonValueKind.Undefined)
            return default!;
        return result.Deserialize<T>(JsonOptions)!;
    }

    /// <summary>Sends a one-way notification (no response expected).</summary>
    public async Task SendNotificationAsync(
        string method,
        object? parameters = null,
        CancellationToken cancellationToken = default)
    {
        var notification = new { jsonrpc = "2.0", method, @params = parameters };
        var json = JsonSerializer.Serialize(notification, JsonOptions);
        await WriteLineAsync(json, cancellationToken).ConfigureAwait(false);
        _logger.LogDebug("ACP → notification {Method}", method);
    }

    // ────────────────────────────────────────────────────────────────────────
    // Read loop
    // ────────────────────────────────────────────────────────────────────────

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ACP read error");
                break;
            }

            if (line is null) break; // process exited
            if (string.IsNullOrWhiteSpace(line)) continue;

            JsonRpcMessage? message;
            try
            {
                message = JsonSerializer.Deserialize<JsonRpcMessage>(line, JsonOptions);
            }
            catch (JsonException ex)
            {
                _logger.LogDebug(ex, "ACP: invalid JSON-RPC: {Line}", line);
                continue;
            }

            if (message is null) continue;

            if (message.IsResponse)
            {
                // Match to a pending request
                if (_pendingRequests.TryRemove(message.Id!.Value, out var tcs))
                {
                    tcs.TrySetResult(message);
                }
                else
                {
                    _logger.LogDebug("ACP: orphan response id={Id}", message.Id);
                }
            }
            else if (message.IsNotification)
            {
                _logger.LogDebug("ACP ← notification {Method}", message.Method);
                try { OnNotification?.Invoke(message); }
                catch (Exception ex) { _logger.LogDebug(ex, "ACP notification handler error"); }
            }
            else if (message.IsRequest)
            {
                // Agent→client request (e.g. session/request_permission, fs/*)
                _logger.LogDebug("ACP ← request {Method} (id={Id})", message.Method, message.Id);
                _ = HandleIncomingRequestAsync(message);
            }
        }

        // Cancel all pending requests
        foreach (var kv in _pendingRequests)
        {
            kv.Value.TrySetCanceled();
        }
    }

    private async Task HandleIncomingRequestAsync(JsonRpcMessage request)
    {
        object? responseObj;
        try
        {
            if (OnRequest is not null)
            {
                responseObj = await OnRequest.Invoke(request).ConfigureAwait(false);
            }
            else
            {
                responseObj = null;
            }

            var response = new
            {
                jsonrpc = "2.0",
                id = request.Id,
                result = responseObj ?? new object(),
            };
            var json = JsonSerializer.Serialize(response, JsonOptions);
            await WriteLineAsync(json, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            var errorResponse = new
            {
                jsonrpc = "2.0",
                id = request.Id,
                error = new { code = -32603, message = ex.Message },
            };
            var json = JsonSerializer.Serialize(errorResponse, JsonOptions);
            try { await WriteLineAsync(json, CancellationToken.None).ConfigureAwait(false); }
            catch { /* best effort */ }
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Write helpers
    // ────────────────────────────────────────────────────────────────────────

    private async Task WriteLineAsync(string line, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _writer.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
            await _writer.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_readCts is not null)
        {
            await _readCts.CancelAsync().ConfigureAwait(false);
            _readCts.Dispose();
        }

        if (_readTask is not null)
        {
            try { await _readTask.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
        }

        _writeLock.Dispose();
    }
}

/// <summary>Exception thrown when the agent returns a JSON-RPC error.</summary>
public sealed class AcpException : Exception
{
    public int Code { get; }
    public new string? Data { get; }

    internal AcpException(int code, string message, string? data = null)
        : base(message)
    {
        Code = code;
        Data = data;
    }
}
