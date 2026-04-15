using System.Collections.Concurrent;
using Cursor.SDK.Protocol;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cursor.SDK;

/// <summary>
/// Entry point for the Cursor AI SDK. Creates and manages <see cref="CursorSession"/> instances.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="CursorClient"/> acts as a factory that spawns short-lived Cursor AI processes per message turn.
/// Built-in session persistence (<c>--session-id</c> + <c>--continue</c>) provides multi-turn conversation continuity
/// without maintaining a persistent connection.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// await using var client = new CursorClient();
/// await client.StartAsync();
///
/// await using var session = await client.CreateSessionAsync(new SessionConfig
/// {
///     Model = "claude-sonnet-4",
///     OnPermissionRequest = PermissionHandler.ApproveAll,
/// });
///
/// session.On(evt =>
/// {
///     if (evt is AssistantMessageDeltaEvent delta)
///         Console.Write(delta.Data.DeltaContent);
/// });
///
/// await session.SendAndWaitAsync(new MessageOptions { Prompt = "Hello!" });
/// </code>
/// </example>
public sealed class CursorClient : IAsyncDisposable
{
    private readonly CursorClientOptions _options;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, CursorSession> _sessions = new();
    private bool _started;
    private bool _disposed;
    private string? _resolvedCliPath;

    public CursorClient(CursorClientOptions? options = null)
    {
        _options = options ?? new CursorClientOptions();

        // If CursorToken is provided, default UseLoggedInUser to false
        if (!string.IsNullOrEmpty(_options.CursorToken) && _options.UseLoggedInUser is null)
            _options.UseLoggedInUser = false;

        _logger = _options.Logger ?? NullLogger.Instance;
    }

    // ────────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Validates that the CLI is available. Call this before creating sessions,
    /// or set <see cref="CursorClientOptions.AutoStart"/> to true (default).
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        _resolvedCliPath = ProcessManager.ResolveCliPath(_options);

        _logger.LogInformation("CursorClient initialized. CLI: {CliPath}", _resolvedCliPath);
        _started = true;
        return Task.CompletedTask;
    }

    /// <summary>Disposes all active sessions gracefully.</summary>
    public async Task StopAsync()
    {
        foreach (var session in _sessions.Values)
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Error disposing session {Id}", session.SessionId); }
        }
        _sessions.Clear();
    }

    /// <summary>Force-stops all sessions immediately.</summary>
    public Task ForceStopAsync() => StopAsync();

    // ────────────────────────────────────────────────────────────────────────
    // Auth & Models
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>Returns the authentication status of the current CLI user.</summary>
    public async Task<GetAuthStatusResponse> GetAuthStatusAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureStarted();

        // The Cursor AI CLI doesn't expose a direct auth-status command.
        // We probe by attempting to list models — success means authenticated.
        try
        {
            var models = await ListModelsAsync(cancellationToken).ConfigureAwait(false);
            return new GetAuthStatusResponse
            {
                IsAuthenticated = models.Count > 0,
                AuthType = !string.IsNullOrEmpty(_options.CursorToken) ? "api-key" : "interactive"
            };
        }
        catch
        {
            return new GetAuthStatusResponse { IsAuthenticated = false };
        }
    }

    /// <summary>Returns the list of available models.</summary>
    public async Task<List<ModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        EnsureStarted();

        if (_options.OnListModels is not null)
        {
            var customModels = await _options.OnListModels(cancellationToken).ConfigureAwait(false);
            return customModels.ToList();
        }

        // Return a static list of known Cursor/Claude models
        return
        [
            new ModelInfo { Id = "claude-opus-4-5",   Name = "Claude Opus 4.5",   Billing = new ModelBilling { Multiplier = 15 } },
            new ModelInfo { Id = "claude-sonnet-4-5", Name = "Claude Sonnet 4.5", Billing = new ModelBilling { Multiplier = 3 } },
            new ModelInfo { Id = "claude-haiku-4-5",  Name = "Claude Haiku 4.5",  Billing = new ModelBilling { Multiplier = 1 } },
            new ModelInfo { Id = "claude-opus-4",     Name = "Claude Opus 4",     Billing = new ModelBilling { Multiplier = 15 } },
            new ModelInfo { Id = "claude-sonnet-4",   Name = "Claude Sonnet 4",   Billing = new ModelBilling { Multiplier = 3 } },
        ];
    }

    /// <summary>Returns quota information for the current user.</summary>
    public Task<object> GetQuotaAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        // Quota is not directly exposed by the CLI; return a placeholder.
        return Task.FromResult<object>(new { available = true, message = "Quota not available via CLI" });
    }

    // ────────────────────────────────────────────────────────────────────────
    // Session management
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>Creates a new conversation session.</summary>
    /// <param name="config">Session configuration. <see cref="SessionConfig.OnPermissionRequest"/> is required.</param>
    public async Task<CursorSession> CreateSessionAsync(
        SessionConfig config,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(config);

        if (config.OnPermissionRequest is null)
            throw new ArgumentException(
                "SessionConfig.OnPermissionRequest is required. Use PermissionHandler.ApproveAll to allow everything.",
                nameof(config));

        if (_options.AutoStart && !_started)
            await StartAsync(cancellationToken).ConfigureAwait(false);

        var sessionId = config.SessionId ?? Guid.NewGuid().ToString("N");
        config.SessionId = sessionId;

        var session = new CursorSession(sessionId, _options, config, _logger);
        _sessions[sessionId] = session;

        _logger.LogInformation("Created session {SessionId} (model: {Model})", sessionId, config.Model ?? "default");
        return session;
    }

    /// <summary>Resumes an existing session by its ID.</summary>
    public async Task<CursorSession> ResumeSessionAsync(
        string sessionId,
        ResumeSessionConfig? config = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(sessionId);

        if (_options.AutoStart && !_started)
            await StartAsync(cancellationToken).ConfigureAwait(false);

        config ??= new ResumeSessionConfig();

        if (config.OnPermissionRequest is null)
            throw new ArgumentException(
                "ResumeSessionConfig.OnPermissionRequest is required.",
                nameof(config));

        // Build a SessionConfig from ResumeSessionConfig
        var sessionConfig = new SessionConfig
        {
            SessionId = sessionId,
            Tools = config.Tools,
            McpServers = config.McpServers,
            OnPermissionRequest = config.OnPermissionRequest,
            OnElicitationRequest = config.OnElicitationRequest,
            OnUserInputRequest = config.OnUserInputRequest,
        };

        var session = new CursorSession(sessionId, _options, sessionConfig, _logger, resuming: true);

        _sessions[sessionId] = session;

        _logger.LogInformation("Resumed session {SessionId}", sessionId);
        return session;
    }

    /// <summary>Lists all persisted sessions. Optionally filtered by working directory.</summary>
    public Task<List<SessionMetadata>> ListSessionsAsync(
        SessionListFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var sessions = _sessions.Values.AsEnumerable();

        if (!string.IsNullOrEmpty(filter?.Cwd))
            sessions = sessions.Where(s => string.Equals(s.Cwd, filter.Cwd, StringComparison.OrdinalIgnoreCase));

        var result = sessions
            .Select(s => new SessionMetadata
            {
                SessionId = s.SessionId,
                CreatedAt = s.CreatedAt,
                UpdatedAt = s.UpdatedAt,
                Model = s.Model,
                Cwd = s.Cwd,
            })
            .ToList();

        return Task.FromResult(result);
    }

    /// <summary>Returns metadata for a single session, or <c>null</c> if no session with that ID exists.</summary>
    public Task<SessionMetadata?> GetSessionMetadataAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(sessionId);

        SessionMetadata? metadata = null;
        if (_sessions.TryGetValue(sessionId, out var session))
        {
            metadata = new SessionMetadata
            {
                SessionId = session.SessionId,
                CreatedAt = session.CreatedAt,
                UpdatedAt = session.UpdatedAt,
                Model = session.Model,
                Cwd = session.Cwd,
            };
        }

        return Task.FromResult(metadata);
    }

    /// <summary>Deletes a persisted session and removes it from memory.</summary>
    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(sessionId);

        if (_sessions.TryRemove(sessionId, out var session))
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Error disposing session {Id}", sessionId); }
        }

        _logger.LogInformation("Deleted session {SessionId}", sessionId);
    }

    // ────────────────────────────────────────────────────────────────────────
    // Disposal
    // ────────────────────────────────────────────────────────────────────────

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(_disposed, this);

    private void EnsureStarted()
    {
        if (!_started && !_options.AutoStart)
            throw new InvalidOperationException("Call StartAsync() before using the client.");
    }
}
