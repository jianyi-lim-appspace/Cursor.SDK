using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Cursor.SDK.Acp;
using Cursor.SDK.Protocol;
using Cursor.SDK.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cursor.SDK;

/// <summary>
/// Entry point for the Cursor AI SDK. Creates and manages <see cref="CursorSession"/> instances.
/// </summary>
/// <remarks>
/// <para>
/// Uses the <b>Agent Client Protocol (ACP)</b> — a JSON-RPC 2.0 standard — to communicate
/// with the Cursor CLI over a single long-lived process. Custom tools registered via
/// <see cref="SessionConfig.Tools"/> are automatically bridged through an embedded MCP server.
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

    // ACP connection — single long-lived agent process
    private AcpConnection? _acpConnection;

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
    /// Starts the ACP connection to the Cursor CLI.
    /// Launches <c>agent acp</c> and performs the initialize + authenticate handshake.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        if (_started) return;

        try
        {
            _acpConnection = new AcpConnection(_options, _logger);
            await _acpConnection.ConnectAsync(cancellationToken).ConfigureAwait(false);

            _logger.LogInformation("CursorClient started via ACP (loadSession={LoadSession})",
                _acpConnection.AgentCapabilities?.LoadSession ?? false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to start ACP connection — sessions will require a valid CLI");
            _acpConnection = null;
        }

        _started = true;
    }

    /// <summary>Disposes all active sessions and stops the ACP connection.</summary>
    public async Task StopAsync()
    {
        foreach (var session in _sessions.Values)
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Error disposing session {Id}", session.SessionId); }
        }
        _sessions.Clear();

        if (_acpConnection is not null)
        {
            await _acpConnection.DisposeAsync().ConfigureAwait(false);
            _acpConnection = null;
        }

        _started = false;
    }

    /// <summary>Force-stops all sessions immediately.</summary>
    public Task ForceStopAsync() => StopAsync();

    // ────────────────────────────────────────────────────────────────────────
    // Auth & Models
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the authentication status by running <c>agent status --format json</c>.
    /// Falls back to the ACP connection state if the CLI call fails.
    /// </summary>
    public async Task<GetAuthStatusResponse> GetAuthStatusAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        try
        {
            var (exitCode, stdout, _) = await RunCliAsync(["status", "--format", "json"], cancellationToken)
                .ConfigureAwait(false);

            if (exitCode == 0 && !string.IsNullOrWhiteSpace(stdout))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(stdout);
                var root = doc.RootElement;

                var isAuthenticated = root.TryGetProperty("isAuthenticated", out var auth) && auth.GetBoolean();
                string? email = null;
                if (root.TryGetProperty("userInfo", out var userInfo) &&
                    userInfo.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    userInfo.TryGetProperty("email", out var emailProp))
                {
                    email = emailProp.GetString();
                }

                return new GetAuthStatusResponse
                {
                    IsAuthenticated = isAuthenticated,
                    AuthType = !string.IsNullOrEmpty(_options.CursorToken) ? "api-key" : "interactive",
                    Email = email,
                };
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "agent status failed; falling back to ACP connection state");
        }

        return new GetAuthStatusResponse
        {
            IsAuthenticated = _acpConnection?.IsConnected ?? false,
            AuthType = !string.IsNullOrEmpty(_options.CursorToken) ? "api-key" : "interactive",
        };
    }

    /// <summary>
    /// Runs the interactive <c>agent login</c> flow. The CLI opens a browser for authentication
    /// (set the <c>NO_OPEN_BROWSER</c> environment variable to print the URL instead).
    /// Requires an interactive terminal.
    /// </summary>
    public async Task<LoginResult> LoginAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        var exitCode = await RunCliInteractiveAsync(["login"], cancellationToken).ConfigureAwait(false);
        return new LoginResult { Success = exitCode == 0 };
    }

    /// <summary>Signs out and clears stored authentication via <c>agent logout</c>.</summary>
    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        await RunCliInteractiveAsync(["logout"], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the list of available models by running <c>agent --list-models</c> (same output as the CLI).
    /// </summary>
    /// <remarks>
    /// The list is not taken from the ACP <c>session/new</c> response, so it matches what you get from
    /// running <c>agent --list-models</c> in a shell (including parsed display names).
    /// </remarks>
    public async Task<List<ModelInfo>> ListModelsAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        if (_options.OnListModels is not null)
        {
            var customModels = await _options.OnListModels(cancellationToken).ConfigureAwait(false);
            return customModels.ToList();
        }

        return await ProcessManager.ListModelsAsync(_options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns quota information for the current user.</summary>
    public Task<object> GetQuotaAsync(CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return Task.FromResult<object>(new { available = true, message = "Quota not available via CLI" });
    }

    // ────────────────────────────────────────────────────────────────────────
    // Session management
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>Creates a new conversation session via ACP.</summary>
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

        // Start an in-process MCP server if custom tools are registered
        InProcessMcpServer? mcpToolServer = null;
        if (config.Tools is { Count: > 0 })
        {
            mcpToolServer = new InProcessMcpServer(config.Tools, _logger, config.ToolInvocationTimeout);
            await mcpToolServer.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        // Build MCP server configs (user-defined + in-process tool server)
        var mcpServers = BuildMcpServerConfigs(config.McpServers, mcpToolServer);

        string sessionId;
        string? selectedModel = config.Model;

        if (_acpConnection is not null)
        {
            // Create ACP session on the agent
            var cwd = config.WorkingDirectory ?? _options.Cwd ?? Directory.GetCurrentDirectory();
            var sessionResult = await _acpConnection.CreateSessionAsync(
                cwd, mcpServers, config.SystemMessage, config.InfiniteSessions, cancellationToken)
                .ConfigureAwait(false);

            sessionId = sessionResult.SessionId;
            selectedModel ??= sessionResult.Models?.CurrentModelId;

            // Set model if specified
            if (!string.IsNullOrEmpty(config.Model))
            {
                var modelId = ResolveModelId(config.Model, sessionResult);
                if (modelId is not null)
                {
                    await _acpConnection.SetConfigOptionAsync(
                        sessionId, "model", modelId, cancellationToken).ConfigureAwait(false);
                    selectedModel = modelId;
                }
            }

            // Set reasoning effort if the agent exposes it as a config option.
            // Current cursor-agent builds only expose "mode" and "model" — effort is
            // baked into the model id (e.g. "...[effort=high]"), so skip when absent.
            if (!string.IsNullOrEmpty(config.ReasoningEffort))
            {
                var supportsEffort = sessionResult.ConfigOptions?
                    .Any(o => o.Id.Equals("reasoningEffort", StringComparison.OrdinalIgnoreCase)) ?? false;

                if (supportsEffort)
                {
                    await _acpConnection.SetConfigOptionAsync(
                        sessionId, "reasoningEffort", config.ReasoningEffort, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    _logger.LogWarning(
                        "Agent does not expose a 'reasoningEffort' config option; ignoring ReasoningEffort='{Effort}'. " +
                        "Pick a model variant with the desired effort instead.",
                        config.ReasoningEffort);
                }
            }
        }
        else
        {
            // No ACP connection (e.g. unit tests with AutoStart=false).
            // Create a local-only session; SendAsync will fail if no connection is available.
            sessionId = config.SessionId ?? Guid.NewGuid().ToString("N");
        }

        config.SessionId = sessionId;

        var session = new CursorSession(
            sessionId, _options, config, _logger,
            acpConnection: _acpConnection, mcpToolServer: mcpToolServer);

        _sessions[sessionId] = session;

        // Synthesize the session-start event so pre-registered OnEvent handlers observe it
        session.EmitSessionStart(selectedModel);

        _logger.LogInformation("Created session {SessionId}", sessionId);
        return session;
    }

    /// <summary>Resumes an existing session by its ID via ACP.</summary>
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

        var sessionConfig = new SessionConfig
        {
            SessionId = sessionId,
            Tools = config.Tools,
            ToolInvocationTimeout = config.ToolInvocationTimeout,
            WorkingDirectory = config.WorkingDirectory,
            McpServers = config.McpServers,
            OnEvent = config.OnEvent,
            Hooks = config.Hooks,
            OnPermissionRequest = config.OnPermissionRequest,
            OnElicitationRequest = config.OnElicitationRequest,
            OnUserInputRequest = config.OnUserInputRequest,
        };

        // Start in-process MCP server if needed
        InProcessMcpServer? mcpToolServer = null;
        if (config.Tools is { Count: > 0 })
        {
            mcpToolServer = new InProcessMcpServer(config.Tools, _logger, config.ToolInvocationTimeout);
            await mcpToolServer.StartAsync(cancellationToken).ConfigureAwait(false);
        }

        // Build MCP configs and load session via ACP (if connected)
        if (_acpConnection is not null)
        {
            var cwd = config.WorkingDirectory ?? _options.Cwd ?? Directory.GetCurrentDirectory();
            var mcpServers = BuildMcpServerConfigs(config.McpServers, mcpToolServer);
            await _acpConnection.LoadSessionAsync(sessionId, cwd, mcpServers, cancellationToken)
                .ConfigureAwait(false);
        }

        var session = new CursorSession(
            sessionId, _options, sessionConfig, _logger,
            acpConnection: _acpConnection, mcpToolServer: mcpToolServer, resuming: true);

        _sessions[sessionId] = session;

        _logger.LogInformation("Resumed ACP session {SessionId}", sessionId);
        return session;
    }

    /// <summary>
    /// Lists all persisted sessions for the workspace by reading from
    /// <c>~/.cursor/chats/{workspaceHash}/</c> on disk.
    /// The workspace hash is the MD5 of the working directory path.
    /// </summary>
    public Task<List<SessionMetadata>> ListSessionsAsync(
        SessionListFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var cwd = filter?.Cwd ?? _options.Cwd ?? Directory.GetCurrentDirectory();
        var workspaceHash = ComputeMd5Hex(cwd);
        var chatsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cursor", "chats", workspaceHash);

        var result = new List<SessionMetadata>();

        if (!Directory.Exists(chatsRoot))
            return Task.FromResult(result);

        foreach (var sessionDir in Directory.EnumerateDirectories(chatsRoot))
        {
            var sessionId = Path.GetFileName(sessionDir);
            var dbPath = Path.Combine(sessionDir, "store.db");
            if (!File.Exists(dbPath))
                continue;

            var metadata = ReadSessionMetadataFromDb(sessionId, dbPath);
            if (metadata is not null)
            {
                metadata.Cwd = cwd;
                result.Add(metadata);
            }
        }

        return Task.FromResult(result);
    }

    private static string ComputeMd5Hex(string input)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>
    /// Reads session metadata from the SQLite <c>store.db</c>.
    /// The <c>meta</c> table stores a single row whose value column is a hex-encoded JSON blob.
    /// </summary>
    private SessionMetadata? ReadSessionMetadataFromDb(string sessionId, string dbPath)
    {
        try
        {
            // Shell out to sqlite3 to avoid a native dependency
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "sqlite3",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add(dbPath);
            psi.ArgumentList.Add("SELECT value FROM meta LIMIT 1;");

            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null) return null;

            var hexOutput = proc.StandardOutput.ReadToEnd().Trim();
            proc.WaitForExit(5000);

            if (string.IsNullOrEmpty(hexOutput))
                return null;

            // The meta value is stored as hex-encoded JSON text
            var jsonBytes = Convert.FromHexString(hexOutput);
            var json = System.Text.Json.JsonDocument.Parse(jsonBytes);
            var root = json.RootElement;

            DateTimeOffset? createdAt = null;
            if (root.TryGetProperty("createdAt", out var createdAtProp) && createdAtProp.TryGetInt64(out var ts))
                createdAt = DateTimeOffset.FromUnixTimeMilliseconds(ts);

            string? name = null;
            if (root.TryGetProperty("name", out var nameProp))
                name = nameProp.GetString();

            return new SessionMetadata
            {
                SessionId = sessionId,
                CreatedAt = createdAt,
                Name = name,
            };
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read session metadata from {DbPath}", dbPath);
            return null;
        }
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

    /// <summary>
    /// Deletes a persisted session — removes it from memory and deletes
    /// the on-disk data at <c>~/.cursor/chats/{workspaceHash}/{sessionId}/</c>.
    /// This is irreversible; the session cannot be resumed after deletion.
    /// </summary>
    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        ArgumentException.ThrowIfNullOrEmpty(sessionId);

        // Dispose in-memory session if tracked
        if (_sessions.TryRemove(sessionId, out var session))
        {
            try { await session.DisposeAsync().ConfigureAwait(false); }
            catch (Exception ex) { _logger.LogDebug(ex, "Error disposing session {Id}", sessionId); }
        }

        // Delete on-disk session data
        var cwd = _options.Cwd ?? Directory.GetCurrentDirectory();
        var workspaceHash = ComputeMd5Hex(cwd);
        var sessionDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".cursor", "chats", workspaceHash, sessionId);

        if (Directory.Exists(sessionDir))
        {
            try
            {
                Directory.Delete(sessionDir, recursive: true);
                _logger.LogInformation("Deleted session {SessionId} from disk", sessionId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete session directory {Path}", sessionDir);
                throw;
            }
        }
        else
        {
            _logger.LogInformation("Deleted session {SessionId} (no disk data found)", sessionId);
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Helpers
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Builds ACP MCP server configs from user-defined servers and the in-process tool server.
    /// </summary>
    private static List<AcpMcpServerConfig> BuildMcpServerConfigs(
        Dictionary<string, object>? sdkMcpServers,
        InProcessMcpServer? mcpToolServer)
    {
        var configs = new List<AcpMcpServerConfig>();

        if (sdkMcpServers is not null)
        {
            foreach (var (name, config) in sdkMcpServers)
            {
                if (config is McpLocalServerConfig local)
                {
                    configs.Add(new AcpMcpStdioServerConfig
                    {
                        Name = name,
                        Command = local.Command,
                        Args = local.Args ?? [],
                        Env = local.Env?.Select(kv => $"{kv.Key}={kv.Value}").ToList() ?? [],
                    });
                }
                else if (config is McpRemoteServerConfig remote)
                {
                    configs.Add(new AcpMcpHttpServerConfig
                    {
                        Name = name,
                        Url = remote.Url,
                        Headers = remote.Headers?.Select(kv => $"{kv.Key}: {kv.Value}").ToList() ?? [],
                    });
                }
            }
        }

        // Add the in-process tool server as an HTTP MCP server
        if (mcpToolServer?.BaseUrl is not null)
        {
            configs.Add(new AcpMcpHttpServerConfig
            {
                Name = "cursor-sdk-tools",
                Url = mcpToolServer.BaseUrl,
            });
        }

        return configs;
    }

    /// <summary>Runs the agent CLI with captured output (non-interactive).</summary>
    private async Task<(int ExitCode, string StdOut, string StdErr)> RunCliAsync(
        IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = ProcessManager.ResolveCliPath(_options),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        if (_options.Environment is not null)
        {
            foreach (var kv in _options.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;
        }

        using var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new CursorException($"Failed to start agent CLI: {psi.FileName}");

        var stdoutTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = proc.StandardError.ReadToEndAsync(cancellationToken);
        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        return (proc.ExitCode, await stdoutTask.ConfigureAwait(false), await stderrTask.ConfigureAwait(false));
    }

    /// <summary>Runs the agent CLI inheriting the parent's console, for interactive flows like login.</summary>
    private async Task<int> RunCliInteractiveAsync(IReadOnlyList<string> args, CancellationToken cancellationToken)
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = ProcessManager.ResolveCliPath(_options),
            UseShellExecute = false,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        if (_options.Environment is not null)
        {
            foreach (var kv in _options.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;
        }

        using var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new CursorException($"Failed to start agent CLI: {psi.FileName}");

        await proc.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return proc.ExitCode;
    }

    /// <summary>Resolves a user-provided model name to a full model ID from the available models.</summary>
    private static string? ResolveModelId(string model, SessionNewResult sessionResult)
    {
        if (sessionResult.Models?.AvailableModels is null) return null;

        // Exact match first
        var exact = sessionResult.Models.AvailableModels
            .FirstOrDefault(m => m.ModelId.Equals(model, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact.ModelId;

        // Prefix match (e.g. "claude-sonnet-4" matches "claude-sonnet-4[thinking=true,...]")
        var prefix = sessionResult.Models.AvailableModels
            .FirstOrDefault(m => m.ModelId.StartsWith(model, StringComparison.OrdinalIgnoreCase) ||
                                 m.Name.Equals(model, StringComparison.OrdinalIgnoreCase));
        return prefix?.ModelId;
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
}
