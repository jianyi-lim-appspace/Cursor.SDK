using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Cursor.SDK.Acp;
using Cursor.SDK.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK;

/// <summary>
/// Represents a single stateful conversation session with the Cursor AI.
/// Created via <see cref="CursorClient.CreateSessionAsync"/> or <see cref="CursorClient.ResumeSessionAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Uses the <b>Agent Client Protocol (ACP)</b> for communication. The session shares a
/// single long-lived <c>agent acp</c> process managed by <see cref="CursorClient"/>.
/// Streaming updates arrive as <c>session/update</c> notifications and are translated
/// into the SDK's event model.
/// </para>
/// <para>
/// Disposing this session releases in-memory resources. Conversation data on disk is preserved
/// so it can be resumed via <see cref="CursorClient.ResumeSessionAsync"/>. To permanently delete
/// session data, use <see cref="CursorClient.DeleteSessionAsync"/>.
/// </para>
/// </remarks>
public sealed class CursorSession : IAsyncDisposable
{
    private readonly CursorClientOptions _clientOptions;
    private readonly SessionConfig _config;
    private readonly ILogger _logger;

    // ACP connection (shared with client, not owned by this session)
    private readonly AcpConnection? _acpConnection;

    // In-process MCP server for custom AIFunction execution
    private readonly InProcessMcpServer? _mcpToolServer;

    // Tracks the last MCP tool call to enrich ACP events that only show "MCP: tool"
    private InProcessMcpServer.ToolCallInfo? _lastMcpToolStart;
    private InProcessMcpServer.ToolCallInfo? _lastMcpToolComplete;
    private readonly SemaphoreSlim _mcpStartSignal = new(0, 1);
    private readonly SemaphoreSlim _mcpCompleteSignal = new(0, 1);

    private volatile PermissionRequestHandler? _permissionHandler;
    private volatile ElicitationHandler? _elicitationHandler;
    private volatile UserInputHandler? _userInputHandler;
    private readonly SessionHooks? _hooks;

    /// <summary>Host capabilities reported by the agent.</summary>
    public SessionCapabilities Capabilities { get; private set; } = new();

    /// <summary>Slash commands discovered for this session.</summary>
    public SlashCommandApi Commands { get; }

    private ImmutableArray<Action<object>> _eventHandlers = [];
    private readonly object _handlersLock = new();

    // Event log for GetMessagesAsync
    private readonly List<SessionEvent> _eventLog = [];
    private readonly object _eventLogLock = new();

    // Decoupled event dispatch: the ACP read loop writes events to this channel; a
    // dedicated loop invokes user handlers so slow handlers can't stall the transport.
    private readonly Channel<SessionEvent> _eventChannel =
        Channel.CreateUnbounded<SessionEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _dispatchTask;

    // Tool execution start times, for DurationMs on completion events
    private readonly ConcurrentDictionary<string, (DateTimeOffset StartedAt, string ToolName)> _toolStartTimes = new();

    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private int _isDisposed;

    /// <summary>Unique identifier for this session.</summary>
    public string SessionId { get; }

    /// <summary>UTC time when this session was created.</summary>
    internal DateTimeOffset CreatedAt { get; }

    /// <summary>UTC time when this session last completed a message turn.</summary>
    internal DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Model identifier configured for this session.</summary>
    internal string? Model { get; }

    /// <summary>Working directory for this session.</summary>
    internal string? Cwd { get; }

    internal CursorSession(
        string sessionId,
        CursorClientOptions clientOptions,
        SessionConfig config,
        ILogger logger,
        AcpConnection? acpConnection = null,
        InProcessMcpServer? mcpToolServer = null,
        bool resuming = false)
    {
        SessionId = sessionId;
        _clientOptions = clientOptions;
        _config = config;
        _logger = logger;
        _acpConnection = acpConnection;
        _mcpToolServer = mcpToolServer;
        _permissionHandler = config.OnPermissionRequest;
        _elicitationHandler = config.OnElicitationRequest;
        _userInputHandler = config.OnUserInputRequest;
        _hooks = config.Hooks;
        CreatedAt = DateTimeOffset.UtcNow;
        UpdatedAt = CreatedAt;
        Model = config.Model;
        Cwd = config.WorkingDirectory ?? clientOptions.Cwd;
        Commands = new SlashCommandApi(this);

        // Pre-registered event handler: sees the SessionStartEvent and everything after
        if (config.OnEvent is { } onEvent)
        {
            lock (_handlersLock)
                _eventHandlers = _eventHandlers.Add(evt => onEvent((SessionEvent)evt));
        }

        _dispatchTask = Task.Run(DispatchLoopAsync);

        RunHookFireAndForget(_hooks?.OnSessionStart, new SessionLifecycleContext { SessionId = sessionId },
            nameof(SessionHooks.OnSessionStart));

        // Subscribe to ACP notifications for this session
        if (_acpConnection?.Transport is { } transport)
        {
            transport.OnNotification += HandleAcpNotification;
            transport.OnRequest += HandleAcpRequest;
        }

        // Subscribe to MCP tool events to enrich ACP "MCP: tool" events
        if (_mcpToolServer is not null)
        {
            _mcpToolServer.OnToolCallStarted += info =>
            {
                _lastMcpToolStart = info;
                try { _mcpStartSignal.Release(); } catch (SemaphoreFullException) { }
            };
            _mcpToolServer.OnToolCallCompleted += info =>
            {
                _lastMcpToolComplete = info;
                try { _mcpCompleteSignal.Release(); } catch (SemaphoreFullException) { }
            };
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Public API
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Subscribes to all session events. The handler receives <see cref="SessionEvent"/> objects;
    /// use pattern matching to handle specific types.
    /// </summary>
    /// <returns>An <see cref="IDisposable"/> that unsubscribes when disposed.</returns>
    public IDisposable On(Action<object> handler)
    {
        lock (_handlersLock)
            _eventHandlers = _eventHandlers.Add(handler);

        return new ActionDisposable(() =>
        {
            lock (_handlersLock)
                _eventHandlers = _eventHandlers.Remove(handler);
        });
    }

    /// <summary>Sends a prompt and returns immediately after the message is queued.</summary>
    /// <returns>A unique message ID for correlating events.</returns>
    public async Task<string> SendAsync(MessageOptions options, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed != 0, this);
        ArgumentNullException.ThrowIfNull(options);

        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RunTurnAsync(options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Sends a prompt and waits for the assistant to finish responding.
    /// </summary>
    public async Task<AssistantMessageEvent?> SendAndWaitAsync(
        MessageOptions options,
        TimeSpan timeout = default,
        CancellationToken cancellationToken = default)
    {
        if (timeout == default) timeout = TimeSpan.FromSeconds(120);

        var tcs = new TaskCompletionSource<AssistantMessageEvent?>(TaskCreationOptions.RunContinuationsAsynchronously);
        AssistantMessageEvent? lastMessage = null;

        using var subscription = On(evt =>
        {
            if (evt is AssistantMessageEvent msg)
                lastMessage = msg;
            else if (evt is SessionIdleEvent)
                tcs.TrySetResult(lastMessage);
            else if (evt is SessionErrorEvent err)
                tcs.TrySetException(new CursorSessionException(err.Data.Message, err.Data.ErrorType));
        });

        await SendAsync(options, cancellationToken).ConfigureAwait(false);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);

        try
        {
            return await tcs.Task.WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"SendAndWaitAsync timed out after {timeout}");
        }
    }

    /// <summary>
    /// Changes the model for this session. The new model takes effect for the next message.
    /// Conversation history is preserved.
    /// </summary>
    /// <param name="model">Model ID to switch to (e.g., "claude-sonnet-4-6", "gpt-4o").</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <example>
    /// <code>
    /// await session.SetModelAsync("claude-sonnet-4-6");
    /// </code>
    /// </example>
    public async Task SetModelAsync(string model, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed != 0, this);
        ArgumentException.ThrowIfNullOrEmpty(model);

        if (_acpConnection is null)
            throw new InvalidOperationException("SetModelAsync requires an ACP connection.");

        await _acpConnection.SetConfigOptionAsync(SessionId, "model", model, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Changes the execution mode for this session.
    /// </summary>
    /// <param name="mode">Mode identifier (e.g., "normal", "plan", "ask").</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <example>
    /// <code>
    /// await session.SetModeAsync("plan");  // switch to planning mode
    /// await session.SetModeAsync("ask");   // switch to Q&amp;A mode
    /// </code>
    /// </example>
    public async Task SetModeAsync(string mode, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed != 0, this);
        ArgumentException.ThrowIfNullOrEmpty(mode);

        if (_acpConnection is null)
            throw new InvalidOperationException("SetModeAsync requires an ACP connection.");

        await _acpConnection.SetConfigOptionAsync(SessionId, "mode", mode, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Retrieves cumulative usage metrics for this session, including total cost,
    /// request counts, per-model token breakdowns, and code change statistics.
    /// </summary>
    [System.Diagnostics.CodeAnalysis.Experimental(Diagnostics.Experimental)]
    public async Task<UsageGetMetricsResult> GetUsageMetricsAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_isDisposed != 0, this);

        if (_acpConnection is null)
            throw new InvalidOperationException("Usage metrics require an ACP connection.");

        return await _acpConnection.GetUsageMetricsAsync(SessionId, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the conversation history for this session.
    /// Attempts to fetch from the CLI agent via ACP, then falls back to reading
    /// from the on-disk SQLite store, and finally to the in-memory event log.
    /// </summary>
    public async Task<IReadOnlyList<SessionEvent>> GetMessagesAsync(CancellationToken cancellationToken = default)
    {
        // 1. Try ACP
        if (_acpConnection is not null)
        {
            try
            {
                var result = await _acpConnection.GetMessagesAsync(SessionId, cancellationToken)
                    .ConfigureAwait(false);

                return result.Events
                    .Select(e =>
                    {
                        var json = e.GetRawText();
                        return SessionEvent.FromJson(json);
                    })
                    .Where(e => e is not null)
                    .ToList()!;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "ACP session/getMessages not available, trying disk fallback");
            }
        }

        // 2. Try reading from disk
        var diskMessages = ReadMessagesFromDisk();
        if (diskMessages.Count > 0)
            return diskMessages;

        // 3. Fall back to in-memory log
        lock (_eventLogLock)
        {
            return _eventLog.ToList();
        }
    }

    /// <summary>
    /// Reads conversation messages from the on-disk SQLite store at
    /// <c>~/.cursor/chats/{md5(cwd)}/{sessionId}/store.db</c>.
    /// Extracts JSON blobs that contain chat messages (role + content).
    /// </summary>
    private List<SessionEvent> ReadMessagesFromDisk()
    {
        var cwd = Cwd ?? _clientOptions.Cwd ?? Directory.GetCurrentDirectory();
        var workspaceHash = Convert.ToHexStringLower(
            MD5.HashData(Encoding.UTF8.GetBytes(cwd)));
        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cursor", "chats", workspaceHash, SessionId, "store.db");

        if (!File.Exists(dbPath))
            return [];

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "sqlite3",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(dbPath);
            // Extract all blobs as hex; one per line, separated by newlines
            psi.ArgumentList.Add("SELECT hex(data) FROM blobs;");

            using var proc = Process.Start(psi);
            if (proc is null) return [];

            var output = proc.StandardOutput.ReadToEnd();
            proc.WaitForExit(10_000);

            var events = new List<SessionEvent>();

            foreach (var hexLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var bytes = Convert.FromHexString(hexLine.Trim());

                    // Try to parse as JSON with a "role" field (conversation message)
                    using var doc = JsonDocument.Parse(bytes);
                    var root = doc.RootElement;

                    if (!root.TryGetProperty("role", out var roleProp))
                        continue;

                    var role = roleProp.GetString();
                    if (role is null)
                        continue;

                    // Extract content — may be a plain string or a JSON array of content blocks
                    string? content = null;
                    if (root.TryGetProperty("content", out var contentProp))
                    {
                        if (contentProp.ValueKind == JsonValueKind.String)
                        {
                            content = contentProp.GetString();
                        }
                        else if (contentProp.ValueKind == JsonValueKind.Array)
                        {
                            // Extract text from content blocks: [{"type":"text","text":"..."},...]
                            var textParts = new List<string>();
                            foreach (var block in contentProp.EnumerateArray())
                            {
                                if (block.TryGetProperty("type", out var typeProp) &&
                                    typeProp.GetString() == "text" &&
                                    block.TryGetProperty("text", out var textProp))
                                {
                                    var text = textProp.GetString();
                                    if (text is not null)
                                        textParts.Add(text);
                                }
                            }
                            content = textParts.Count > 0 ? string.Join("\n", textParts) : null;
                        }
                    }

                    if (content is null)
                        continue;

                    // Skip system messages — they're internal prompt instructions
                    if (role == "system")
                        continue;

                    SessionEvent evt = role switch
                    {
                        "user" => new UserMessageEvent
                        {
                            Data = new UserMessageData { Content = content },
                        },
                        "assistant" => new AssistantMessageEvent
                        {
                            Data = new AssistantMessageData { Content = content },
                        },
                        _ => null!,
                    };

                    if (evt is not null)
                        events.Add(evt);
                }
                catch
                {
                    // Not valid JSON or not a message blob — skip
                }
            }

            return events;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read messages from {DbPath}", dbPath);
            return [];
        }
    }

    /// <summary>
    /// Interrupts the currently running generation. The session remains usable —
    /// send another message to continue the conversation.
    /// </summary>
    public async Task InterruptAsync(CancellationToken cancellationToken = default)
    {
        if (_acpConnection is not null)
        {
            await _acpConnection.CancelAsync(SessionId, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Aborts the currently running generation and emits an <see cref="AbortEvent"/>.
    /// Use <see cref="InterruptAsync"/> to stop the turn without the abort event.
    /// </summary>
    public async Task AbortAsync(CancellationToken cancellationToken = default)
    {
        await InterruptAsync(cancellationToken).ConfigureAwait(false);

        DispatchEvent(new AbortEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new AbortData { Reason = "user-requested" }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;

        // Fire the session-end hook before tearing anything down
        if (_hooks?.OnSessionEnd is { } onSessionEnd)
        {
            try
            {
                await onSessionEnd(new SessionLifecycleContext { SessionId = SessionId }, CancellationToken.None)
                    .WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "OnSessionEnd hook threw");
            }
        }

        // Unsubscribe from ACP notifications
        if (_acpConnection?.Transport is { } transport)
        {
            transport.OnNotification -= HandleAcpNotification;
            transport.OnRequest -= HandleAcpRequest;
        }

        // Drain the event dispatch loop so queued events reach handlers
        _eventChannel.Writer.TryComplete();
        try { await _dispatchTask.ConfigureAwait(false); }
        catch (Exception ex) { _logger.LogDebug(ex, "Event dispatch loop terminated abnormally"); }

        // Stop the in-process MCP server
        if (_mcpToolServer is not null)
            await _mcpToolServer.DisposeAsync().ConfigureAwait(false);

        _sendLock.Dispose();
        _mcpStartSignal.Dispose();
        _mcpCompleteSignal.Dispose();
    }

    // ────────────────────────────────────────────────────────────────────────
    // ACP turn execution
    // ────────────────────────────────────────────────────────────────────────

    private async Task<string> RunTurnAsync(MessageOptions options, CancellationToken cancellationToken)
    {
        var messageId = Guid.NewGuid().ToString("N");
        var prompt = options.Prompt;

        // Prompt rewrite hook
        if (_hooks?.OnUserPromptSubmitted is { } onPromptSubmitted)
        {
            try
            {
                var rewritten = await onPromptSubmitted(
                    new UserPromptSubmittedContext { SessionId = SessionId, Prompt = prompt },
                    cancellationToken).ConfigureAwait(false);
                if (rewritten is not null)
                    prompt = rewritten;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "OnUserPromptSubmitted hook threw; using original prompt");
            }
        }

        // Per-message mode switch (persists until changed again)
        if (!string.IsNullOrEmpty(options.Mode) && _acpConnection is not null)
        {
            await _acpConnection.SetConfigOptionAsync(SessionId, "mode", options.Mode, cancellationToken)
                .ConfigureAwait(false);
        }

        var blocks = BuildContentBlocks(prompt, options.Attachments);

        // Emit user message event
        AppendAndDispatch(new UserMessageEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new UserMessageData { Content = prompt }
        });

        AppendAndDispatch(new AssistantTurnStartEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new AssistantTurnStartData { MessageId = messageId }
        });

        try
        {
            // Send prompt via ACP — this blocks until the agent finishes the turn.
            // Streaming updates arrive via HandleAcpNotification during this time.
            var result = await _acpConnection!.PromptAsync(SessionId, blocks, cancellationToken)
                .ConfigureAwait(false);

            AppendAndDispatch(new AssistantTurnEndEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Data = new AssistantTurnEndData { MessageId = messageId, StopReason = result.StopReason }
            });

            // Emit idle event when the turn completes
            AppendAndDispatch(new SessionIdleEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Data = new SessionIdleData()
            });
        }
        catch (AcpException ex)
        {
            _logger.LogWarning(ex, "ACP prompt error for session {SessionId}", SessionId);

            AppendAndDispatch(new AssistantTurnEndEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Data = new AssistantTurnEndData { MessageId = messageId, StopReason = "error" }
            });

            var strategy = await InvokeErrorHookAsync("acp_error", ex.Message, ex, cancellationToken)
                .ConfigureAwait(false);

            if (strategy != ErrorStrategy.Skip)
            {
                AppendAndDispatch(new SessionErrorEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = DateTimeOffset.UtcNow,
                    Data = new SessionErrorData
                    {
                        ErrorType = "acp_error",
                        Message = ex.Message,
                    }
                });
            }
        }
        finally
        {
            UpdatedAt = DateTimeOffset.UtcNow;
        }

        return messageId;
    }

    /// <summary>Builds ACP content blocks for a prompt, validating attachment support.</summary>
    private List<ContentBlock> BuildContentBlocks(string prompt, List<UserMessageAttachment>? attachments)
    {
        var blocks = new List<ContentBlock> { new() { Type = "text", Text = prompt } };
        if (attachments is not { Count: > 0 }) return blocks;

        var imageSupported = _acpConnection?.AgentCapabilities?.PromptCapabilities?.Image ?? false;
        if (!imageSupported)
            throw new CursorException("The agent does not support image attachments (promptCapabilities.image is false).");

        foreach (var attachment in attachments)
        {
            if (attachment.Data is null || attachment.MediaType is null)
                throw new CursorException("Attachment requires both Data and MediaType. Use UserMessageAttachment.FromFile().");

            blocks.Add(new ContentBlock
            {
                Type = "image",
                MimeType = attachment.MediaType,
                Data = Convert.ToBase64String(attachment.Data),
            });
        }

        return blocks;
    }

    private async Task<ErrorStrategy?> InvokeErrorHookAsync(
        string errorType, string message, Exception? exception, CancellationToken cancellationToken)
    {
        if (_hooks?.OnErrorOccurred is not { } onError) return null;

        try
        {
            return await onError(new SessionErrorContext
            {
                SessionId = SessionId,
                ErrorType = errorType,
                Message = message,
                Exception = exception,
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "OnErrorOccurred hook threw");
            return null;
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // ACP notification → SessionEvent translation
    // ────────────────────────────────────────────────────────────────────────

    private void HandleAcpNotification(JsonRpcMessage notification)
    {
        if (notification.Method != "session/update") return;
        if (notification.Params is not { } paramsEl) return;

        // Check session ID matches
        if (paramsEl.TryGetProperty("sessionId", out var sidProp) &&
            sidProp.GetString() != SessionId)
            return;

        if (!paramsEl.TryGetProperty("update", out var update)) return;
        if (!update.TryGetProperty("sessionUpdate", out var kindProp)) return;

        var kind = kindProp.GetString();
        var now = DateTimeOffset.UtcNow;

        switch (kind)
        {
            case SessionUpdateKind.AgentMessageChunk:
            {
                var text = ExtractTextContent(update);
                if (text is not null)
                {
                    AppendAndDispatch(new AssistantMessageDeltaEvent
                    {
                        Id = Guid.NewGuid(),
                        Timestamp = now,
                        Data = new AssistantMessageDeltaData { DeltaContent = text },
                    });
                }
                break;
            }

            case SessionUpdateKind.ToolCall:
            {
                var toolCallId = GetString(update, "toolCallId") ?? "";
                var title = GetString(update, "title") ?? "";
                var toolKind = GetString(update, "kind");

                // Enrich generic "MCP: tool" with real tool name from our MCP server
                var mcpInfo = Interlocked.Exchange(ref _lastMcpToolStart, null);
                var toolName = title;
                var mcpServerName = (string?)null;
                var mcpToolName = (string?)null;

                if (mcpInfo is null && IsMcpGenericTitle(title) && _mcpToolServer is not null)
                {
                    // The MCP HTTP request may arrive slightly after the ACP notification.
                    // Wait briefly for the in-process MCP server to receive the call.
                    _mcpStartSignal.Wait(TimeSpan.FromMilliseconds(500));
                    mcpInfo = Interlocked.Exchange(ref _lastMcpToolStart, null);
                }

                object? arguments;
                if (mcpInfo is not null && IsMcpGenericTitle(title))
                {
                    toolName = mcpInfo.ToolName;
                    mcpServerName = "cursor-sdk-tools";
                    mcpToolName = mcpInfo.ToolName;
                    arguments = mcpInfo.Arguments;
                }
                else if (IsMcpGenericTitle(title))
                {
                    // External MCP server — extract tool name from title as fallback
                    toolName = ExtractMcpToolNameFromTitle(title) ?? title;
                    arguments = ExtractToolArguments(update);
                }
                else
                {
                    // Built-in tool (Read, Grep, Edit, etc.) — capture raw update as arguments
                    arguments = ExtractToolArguments(update);
                }

                _toolStartTimes[toolCallId] = (now, toolName);

                RunHookFireAndForget(_hooks?.OnPreToolUse, new PreToolUseContext
                {
                    SessionId = SessionId,
                    ToolCallId = toolCallId,
                    ToolName = toolName,
                    Arguments = arguments,
                }, nameof(SessionHooks.OnPreToolUse));

                AppendAndDispatch(new ToolExecutionStartEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new ToolExecutionStartData
                    {
                        ToolCallId = toolCallId,
                        ToolName = toolName,
                        Kind = toolKind,
                        McpServerName = mcpServerName,
                        McpToolName = mcpToolName,
                        Arguments = arguments,
                    },
                });
                break;
            }

            case SessionUpdateKind.ToolCallUpdate:
            {
                var toolCallId = GetString(update, "toolCallId") ?? "";
                var status = GetString(update, "status");
                var title = GetString(update, "title");
                var toolKind = GetString(update, "kind");

                if (status is "in_progress" or "pending")
                {
                    AppendAndDispatch(new ToolExecutionProgressEvent
                    {
                        Id = Guid.NewGuid(),
                        Timestamp = now,
                        Ephemeral = true,
                        Data = new ToolExecutionProgressData
                        {
                            ToolCallId = toolCallId,
                            ToolName = title,
                            Status = status,
                            Content = ExtractToolCallContent(update),
                        },
                    });
                }
                else if (status is "completed" or "failed")
                {
                    var succeeded = status == "completed";

                    // Try ACP content blocks first, then fall back to MCP server info
                    var contentText = ExtractToolCallContent(update);
                    var mcpInfo = Interlocked.Exchange(ref _lastMcpToolComplete, null);

                    if (mcpInfo is null && IsMcpGenericTitle(title) && _mcpToolServer is not null)
                    {
                        _mcpCompleteSignal.Wait(TimeSpan.FromMilliseconds(500));
                        mcpInfo = Interlocked.Exchange(ref _lastMcpToolComplete, null);
                    }

                    ToolExecutionCompleteResult? result = null;
                    ToolExecutionCompleteError? error = null;
                    var resolvedName = title;

                    if (mcpInfo is not null)
                    {
                        if (IsMcpGenericTitle(title))
                            resolvedName = mcpInfo.ToolName;

                        if (mcpInfo.Success)
                        {
                            var text = mcpInfo.ResultText ?? contentText ?? "";
                            result = new ToolExecutionCompleteResult
                            {
                                Content = text,
                                DetailedContent = text,
                            };
                        }
                        else
                        {
                            error = new ToolExecutionCompleteError
                            {
                                Message = mcpInfo.ErrorMessage ?? "Tool execution failed",
                            };
                        }
                    }
                    else if (succeeded && contentText is not null)
                    {
                        result = new ToolExecutionCompleteResult
                        {
                            Content = contentText,
                            DetailedContent = contentText,
                        };
                    }
                    else if (!succeeded)
                    {
                        error = new ToolExecutionCompleteError
                        {
                            Message = contentText ?? "Tool execution failed",
                        };
                    }

                    // For MCP titles without server info, extract a cleaner name
                    if (IsMcpGenericTitle(resolvedName))
                        resolvedName = ExtractMcpToolNameFromTitle(resolvedName) ?? resolvedName;

                    double? durationMs = null;
                    if (_toolStartTimes.TryRemove(toolCallId, out var started))
                    {
                        durationMs = (now - started.StartedAt).TotalMilliseconds;
                        resolvedName ??= started.ToolName;
                    }

                    RunHookFireAndForget(_hooks?.OnPostToolUse, new PostToolUseContext
                    {
                        SessionId = SessionId,
                        ToolCallId = toolCallId,
                        ToolName = resolvedName,
                        Success = succeeded,
                        DurationMs = durationMs,
                        Result = result?.Content,
                        ErrorMessage = error?.Message,
                    }, nameof(SessionHooks.OnPostToolUse));

                    AppendAndDispatch(new ToolExecutionCompleteEvent
                    {
                        Id = Guid.NewGuid(),
                        Timestamp = now,
                        Data = new ToolExecutionCompleteData
                        {
                            ToolCallId = toolCallId,
                            ToolName = resolvedName,
                            Success = succeeded,
                            Result = result,
                            Error = error,
                            Kind = toolKind,
                            DurationMs = durationMs,
                        },
                    });
                }
                break;
            }

            case SessionUpdateKind.Plan:
            {
                var content = ExtractTextContent(update);
                var planTitle = GetString(update, "title");
                var planId = GetString(update, "id");
                // Infer operation: if content is present it's create/update, otherwise could be delete
                var operation = content is not null ? "update" : "delete";
                if (planId is not null && content is not null)
                    operation = "create";

                AppendAndDispatch(new SessionPlanChangedEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new SessionPlanChangedData
                    {
                        Operation = operation,
                        Content = content,
                        Title = planTitle,
                        Id = planId,
                    },
                });
                break;
            }

            case SessionUpdateKind.CurrentModeUpdate:
            {
                var modeId = GetString(update, "modeId") ?? "";
                var modeName = GetString(update, "modeName");

                AppendAndDispatch(new SessionModeChangedEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new SessionModeChangedData
                    {
                        NewMode = modeId,
                        ModeName = modeName,
                    },
                });
                break;
            }

            case SessionUpdateKind.ConfigOptionUpdate:
            {
                var configId = GetString(update, "configId") ?? "";
                var value = GetString(update, "value") ?? "";
                var name = GetString(update, "name");

                AppendAndDispatch(new ConfigOptionUpdateEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new ConfigOptionUpdateData
                    {
                        ConfigId = configId,
                        Value = value,
                        Name = name,
                    },
                });
                break;
            }

            case SessionUpdateKind.AvailableCommandsUpdate:
            {
                var commands = new List<CommandsChangedCommand>();
                if (update.TryGetProperty("commands", out var cmdsArr) &&
                    cmdsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var cmd in cmdsArr.EnumerateArray())
                    {
                        var cmdName = GetString(cmd, "name");
                        if (cmdName is not null)
                        {
                            commands.Add(new CommandsChangedCommand
                            {
                                Name = cmdName,
                                Description = GetString(cmd, "description"),
                            });
                        }
                    }
                }

                Commands.Update(commands);

                AppendAndDispatch(new CommandsChangedEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new CommandsChangedData { Commands = [.. commands] },
                });
                break;
            }

            case SessionUpdateKind.SessionInfoUpdate:
            {
                // Extract info from the update — may be a nested "info" object or top-level fields
                var infoType = GetString(update, "infoType") ?? "status";
                var message = GetString(update, "message") ?? "";

                // Try nested info object if top-level fields are empty
                if (string.IsNullOrEmpty(message) &&
                    update.TryGetProperty("info", out var infoObj) &&
                    infoObj.ValueKind == JsonValueKind.Object)
                {
                    infoType = GetString(infoObj, "infoType") ?? infoType;
                    message = GetString(infoObj, "message") ?? infoObj.GetRawText();
                }

                AppendAndDispatch(new SessionInfoEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = now,
                    Data = new SessionInfoData
                    {
                        InfoType = infoType,
                        Message = message,
                    },
                });
                break;
            }
        }
    }

    /// <summary>Handles incoming agent→client requests (permissions, fs, terminal).</summary>
    private async Task<object?> HandleAcpRequest(JsonRpcMessage request)
    {
        return request.Method switch
        {
            "session/request_permission" => await HandlePermissionRequest(request).ConfigureAwait(false),
            "session/elicitation" or "session/ui_elicitation" => await HandleElicitationRequest(request).ConfigureAwait(false),
            "session/ask_user" or "session/user_input" => await HandleUserInputRequest(request).ConfigureAwait(false),
            _ => new object(), // accept unknown methods gracefully
        };
    }

    private async Task<object?> HandlePermissionRequest(JsonRpcMessage request)
    {
        // Extract tool call info for the event pair
        string? evtToolName = null, evtToolCallId = null, evtKind = null;
        if (request.Params is { } pInfo && pInfo.TryGetProperty("toolCall", out var tcInfo))
        {
            evtToolName = tcInfo.TryGetProperty("title", out var t) ? t.GetString() : null;
            evtToolCallId = tcInfo.TryGetProperty("toolCallId", out var tid2) ? tid2.GetString() : null;
            evtKind = tcInfo.TryGetProperty("kind", out var k2) ? k2.GetString() : null;
        }

        AppendAndDispatch(new PermissionRequestedEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Ephemeral = true,
            Data = new PermissionRequestedData
            {
                ToolCallId = evtToolCallId,
                ToolName = evtToolName,
                Kind = evtKind,
            },
        });

        var outcome = await ResolvePermissionAsync(request).ConfigureAwait(false);

        AppendAndDispatch(new PermissionCompletedEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Ephemeral = true,
            Data = new PermissionCompletedData
            {
                ToolCallId = evtToolCallId,
                ToolName = evtToolName,
                Outcome = outcome.Approved ? "approved" : "denied",
            },
        });

        return outcome.Result;
    }

    private async Task<(bool Approved, object? Result)> ResolvePermissionAsync(JsonRpcMessage request)
    {
        var handler = _permissionHandler;
        if (handler is null || handler == PermissionHandler.ApproveAll)
        {
            // Auto-approve: find the "allow_once" or "allow_always" option
            if (request.Params is { } p && p.TryGetProperty("options", out var optionsEl))
            {
                foreach (var opt in optionsEl.EnumerateArray())
                {
                    var optionKind = opt.TryGetProperty("kind", out var k) ? k.GetString() : null;
                    if (optionKind is "allow_once" or "allow_always")
                    {
                        var optionId = opt.TryGetProperty("optionId", out var oid)
                            ? oid.GetString() ?? "" : "";
                        return (true, new PermissionOutcomeResult
                        {
                            Outcome = new PermissionOutcome
                            {
                                OutcomeKind = "selected",
                                OptionId = optionId,
                            },
                        });
                    }
                }
            }
        }

        // Call user's permission handler
        var permRequest = new PermissionRequest();
        if (request.Params is { } prms)
        {
            if (prms.TryGetProperty("toolCall", out var tc))
            {
                permRequest.ToolName = tc.TryGetProperty("title", out var tt) ? tt.GetString() : null;
                permRequest.ToolCallId = tc.TryGetProperty("toolCallId", out var tid) ? tid.GetString() : null;
                permRequest.Kind = tc.TryGetProperty("kind", out var kk) ? kk.GetString() : null;
            }
        }

        var result = await handler!(permRequest, new PermissionInvocation { SessionId = SessionId })
            .ConfigureAwait(false);

        // Map SDK permission result to ACP outcome
        var approved = result.Kind == PermissionRequestResultKind.Approved;

        if (request.Params is { } par && par.TryGetProperty("options", out var opts))
        {
            var targetKind = approved ? "allow_once" : "reject_once";
            foreach (var opt in opts.EnumerateArray())
            {
                var optKind = opt.TryGetProperty("kind", out var k) ? k.GetString() : null;
                if (optKind == targetKind)
                {
                    return (approved, new PermissionOutcomeResult
                    {
                        Outcome = new PermissionOutcome
                        {
                            OutcomeKind = "selected",
                            OptionId = opt.TryGetProperty("optionId", out var oid) ? oid.GetString() ?? "" : "",
                        },
                    });
                }
            }
        }

        return (false, new PermissionOutcomeResult
        {
            Outcome = new PermissionOutcome { OutcomeKind = "dismissed" },
        });
    }

    private async Task<object?> HandleElicitationRequest(JsonRpcMessage request)
    {
        var handler = _elicitationHandler;
        if (handler is null)
        {
            // No handler registered — cancel the elicitation
            return new { action = "cancel" };
        }

        var context = new ElicitationContext { SessionId = SessionId };

        if (request.Params is { } p)
        {
            context.Message = p.TryGetProperty("message", out var msg) ? msg.GetString() : null;
            context.Mode = p.TryGetProperty("mode", out var mode) ? mode.GetString() : null;
            context.ElicitationSource = p.TryGetProperty("elicitationSource", out var src) ? src.GetString() : null;

            if (p.TryGetProperty("requestedSchema", out var schema))
                context.RequestedSchema = schema.Clone();
        }

        try
        {
            var result = await handler(context).ConfigureAwait(false);
            return new
            {
                action = result.Action switch
                {
                    SessionUiElicitationResultAction.Accept => "accept",
                    SessionUiElicitationResultAction.Decline => "decline",
                    _ => "cancel",
                },
                content = result.Content,
            };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Elicitation handler threw; cancelling");
            return new { action = "cancel" };
        }
    }

    private async Task<object?> HandleUserInputRequest(JsonRpcMessage request)
    {
        var handler = _userInputHandler;
        if (handler is null)
        {
            // No handler registered — return empty answer
            return new { answer = (string?)null };
        }

        var userRequest = new UserInputRequest();

        if (request.Params is { } p)
        {
            userRequest.Question = p.TryGetProperty("question", out var q) ? q.GetString() : null;
            userRequest.AllowFreeform = !p.TryGetProperty("allowFreeform", out var af) || af.GetBoolean();

            if (p.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array)
            {
                userRequest.Choices = [];
                foreach (var c in choices.EnumerateArray())
                {
                    var val = c.GetString();
                    if (val is not null)
                        userRequest.Choices.Add(val);
                }
            }
        }

        AppendAndDispatch(new UserInputRequestedEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Ephemeral = true,
            Data = new UserInputRequestedData
            {
                Question = userRequest.Question,
                Choices = userRequest.Choices,
                AllowFreeform = userRequest.AllowFreeform,
            },
        });

        try
        {
            var result = await handler(userRequest, new UserInputInvocation { SessionId = SessionId })
                .ConfigureAwait(false);

            AppendAndDispatch(new UserInputCompletedEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Ephemeral = true,
                Data = new UserInputCompletedData
                {
                    Answer = result.Answer,
                    WasFreeform = result.WasFreeform,
                },
            });

            return new { answer = result.Answer, wasFreeform = result.WasFreeform };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "User input handler threw; returning null answer");

            AppendAndDispatch(new UserInputCompletedEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Ephemeral = true,
                Data = new UserInputCompletedData { Answer = null, WasFreeform = false },
            });

            return new { answer = (string?)null };
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Helpers
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>Returns true if the title is a generic MCP placeholder (e.g. "MCP: tool").</summary>
    private static bool IsMcpGenericTitle(string? title)
        => title is not null &&
           title.StartsWith("MCP:", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Extracts a cleaner tool name from an MCP title like "MCP: server-name" or "MCP: toolName".
    /// Returns null if the title cannot be parsed.
    /// </summary>
    private static string? ExtractMcpToolNameFromTitle(string? title)
    {
        if (title is null || !title.StartsWith("MCP:", StringComparison.OrdinalIgnoreCase))
            return null;
        var rest = title.Substring(4).Trim();
        return string.IsNullOrEmpty(rest) ? null : rest;
    }

    /// <summary>
    /// Extracts tool-specific arguments from an ACP update element.
    /// Returns a <see cref="JsonElement"/> containing all properties except the known metadata
    /// fields (<c>sessionUpdate</c>, <c>toolCallId</c>, <c>title</c>, <c>kind</c>, <c>status</c>).
    /// Returns null if no extra properties are found.
    /// </summary>
    private static JsonElement? ExtractToolArguments(JsonElement update)
    {
        if (update.ValueKind != JsonValueKind.Object) return null;

        var extras = new Dictionary<string, JsonElement>();
        foreach (var prop in update.EnumerateObject())
        {
            // Skip known metadata fields — keep only tool-specific data
            if (prop.Name is "sessionUpdate" or "toolCallId" or "title" or "kind" or "status")
                continue;
            extras[prop.Name] = prop.Value.Clone();
        }

        if (extras.Count == 0) return null;

        // Serialize to a new JsonElement so it's self-contained
        return JsonSerializer.SerializeToElement(extras);
    }

    private static string? GetString(JsonElement el, string propertyName)
        => el.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;

    /// <summary>
    /// Extracts text from ACP tool_call_update content blocks.
    /// ACP sends: <c>"content": [{"type":"content","content":{"type":"text","text":"..."}}]</c>
    /// or diff blocks, terminal blocks, etc.
    /// </summary>
    private static string? ExtractToolCallContent(JsonElement update)
    {
        if (!update.TryGetProperty("content", out var contentArr) ||
            contentArr.ValueKind != JsonValueKind.Array)
            return null;

        var sb = new System.Text.StringBuilder();
        foreach (var block in contentArr.EnumerateArray())
        {
            var blockType = GetString(block, "type");

            if (blockType == "content" &&
                block.TryGetProperty("content", out var inner))
            {
                var innerType = GetString(inner, "type");
                if (innerType == "text")
                {
                    var text = GetString(inner, "text");
                    if (text is not null) sb.Append(text);
                }
            }
            else if (blockType == "diff")
            {
                var path = GetString(block, "path") ?? "";
                sb.Append($"[diff: {path}]");
            }
            else if (blockType == "terminal")
            {
                sb.Append("[terminal output]");
            }
        }

        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static string? ExtractTextContent(JsonElement update)
    {
        if (update.TryGetProperty("content", out var content) &&
            content.TryGetProperty("type", out var typeProp) &&
            typeProp.GetString() == "text" &&
            content.TryGetProperty("text", out var textProp))
        {
            return textProp.GetString();
        }

        return null;
    }

    private void AppendAndDispatch(SessionEvent evt)
    {
        lock (_eventLogLock)
            _eventLog.Add(evt);

        DispatchEvent(evt);
    }

    private void DispatchEvent(SessionEvent evt) => _eventChannel.Writer.TryWrite(evt);

    /// <summary>
    /// Dedicated dispatch loop: drains the event channel and invokes user handlers,
    /// so slow handlers never stall the ACP transport read loop.
    /// </summary>
    private async Task DispatchLoopAsync()
    {
        await foreach (var evt in _eventChannel.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            var handlers = _eventHandlers;
            foreach (var handler in handlers)
            {
                try { handler(evt); }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Exception in session event handler");
                }
            }
        }
    }

    /// <summary>Synthesizes the session-start event so pre-registered handlers observe it.</summary>
    internal void EmitSessionStart(string? selectedModel)
    {
        AppendAndDispatch(new SessionStartEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new SessionStartData
            {
                SessionId = SessionId,
                Producer = "cursor-sdk",
                SelectedModel = selectedModel,
            },
        });
    }

    /// <summary>Runs an observational hook without blocking the caller.</summary>
    private void RunHookFireAndForget<TContext>(
        Func<TContext, CancellationToken, Task>? hook, TContext context, string hookName)
    {
        if (hook is null) return;

        _ = Task.Run(async () =>
        {
            try { await hook(context, CancellationToken.None).ConfigureAwait(false); }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "{Hook} hook threw", hookName);
            }
        });
    }
}
