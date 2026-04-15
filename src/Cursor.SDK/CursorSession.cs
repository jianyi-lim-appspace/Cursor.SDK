using System.Collections.Immutable;
using System.Text.Json;
using Cursor.SDK.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cursor.SDK;

/// <summary>
/// Represents a single stateful conversation session with the Cursor AI.
/// Created via <see cref="CursorClient.CreateSessionAsync"/> or <see cref="CursorClient.ResumeSessionAsync"/>.
/// </summary>
/// <remarks>
/// <para>
/// Each call to <see cref="SendAsync"/> spawns a short-lived Cursor CLI process. Multi-turn conversations
/// are maintained by passing <c>--resume &lt;sessionId&gt;</c> to the CLI on every invocation —
/// the CLI creates a fresh session if the ID is unknown, or continues the existing one if known.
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

    private volatile PermissionRequestHandler? _permissionHandler;

    private ImmutableArray<Action<object>> _eventHandlers = ImmutableArray<Action<object>>.Empty;
    private readonly object _handlersLock = new();

    // Event log for GetMessagesAsync
    private readonly List<SessionEvent> _eventLog = [];
    private readonly object _eventLogLock = new();

    // Current running transport (if any)
    private StreamJsonTransport? _currentTransport;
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
        bool resuming = false)
    {
        SessionId = sessionId;
        _clientOptions = clientOptions;
        _config = config;
        _logger = logger;
        _permissionHandler = config.OnPermissionRequest;
        CreatedAt = DateTimeOffset.UtcNow;
        UpdatedAt = CreatedAt;
        Model = config.Model;
        Cwd = clientOptions.Cwd;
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
            return await RunTurnAsync(options.Prompt, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>
    /// Sends a prompt and waits for the assistant to finish responding.
    /// </summary>
    /// <param name="options">The message options.</param>
    /// <param name="timeout">How long to wait. Default: 120 seconds.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The final <see cref="AssistantMessageEvent"/>, or null if the session idled without a message.</returns>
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

    /// <summary>Returns all events recorded for this session (conversation history).</summary>
    public Task<IReadOnlyList<SessionEvent>> GetMessagesAsync(CancellationToken cancellationToken = default)
    {
        lock (_eventLogLock)
        {
            return Task.FromResult<IReadOnlyList<SessionEvent>>(_eventLog.ToList());
        }
    }

    /// <summary>Aborts the currently running generation by killing the CLI process.</summary>
    public async Task AbortAsync(CancellationToken cancellationToken = default)
    {
        var transport = _currentTransport;
        if (transport is not null)
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            _currentTransport = null;

            DispatchEvent(new AbortEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Data = new AbortData { Reason = "user-requested" }
            });
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;

        var transport = _currentTransport;
        if (transport is not null)
            await transport.DisposeAsync().ConfigureAwait(false);

        _sendLock.Dispose();
    }

    // ────────────────────────────────────────────────────────────────────────
    // Internal turn execution
    // ────────────────────────────────────────────────────────────────────────

    private async Task<string> RunTurnAsync(string prompt, CancellationToken cancellationToken)
    {
        var messageId = Guid.NewGuid().ToString("N");
        var approveAll = _permissionHandler == PermissionHandler.ApproveAll;

        var processManager = new ProcessManager(_logger);
        var transport = new StreamJsonTransport(processManager, _logger);
        _currentTransport = transport;

        try
        {
            await processManager.StartAsync(
                _clientOptions,
                prompt,
                _config,
                SessionId,
                approveAll,
                cancellationToken).ConfigureAwait(false);

            // Emit user message event
            AppendAndDispatch(new UserMessageEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = DateTimeOffset.UtcNow,
                Data = new UserMessageData { Content = prompt }
            });

            // Process stdout messages
            await foreach (var rawMessage in transport.ReadMessagesAsync(cancellationToken).ConfigureAwait(false))
            {
                var evt = EventTranslator.Translate(rawMessage, SessionId);
                if (evt is not null)
                    AppendAndDispatch(evt);
            }

            // If the process exited with an error, emit an error event
            if (processManager.ExitCode.HasValue && processManager.ExitCode != 0)
            {
                _logger.LogWarning("CLI process exited with code {Code}. Stderr: {Stderr}",
                    processManager.ExitCode, processManager.StdErr);
                AppendAndDispatch(new SessionErrorEvent
                {
                    Id = Guid.NewGuid(),
                    Timestamp = DateTimeOffset.UtcNow,
                    Data = new SessionErrorData
                    {
                        ErrorType = "agent_crash",
                        Message = $"CLI exited with code {processManager.ExitCode}. {processManager.StdErr}"
                    }
                });
            }
        }
        finally
        {
            _currentTransport = null;
            await transport.DisposeAsync().ConfigureAwait(false);
            UpdatedAt = DateTimeOffset.UtcNow;
        }

        return messageId;
    }

    private void AppendAndDispatch(SessionEvent evt)
    {
        lock (_eventLogLock)
            _eventLog.Add(evt);

        DispatchEvent(evt);
    }

    private void DispatchEvent(SessionEvent evt)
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
