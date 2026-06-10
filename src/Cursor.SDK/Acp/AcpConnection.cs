using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Cursor.SDK.Protocol;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK.Acp;

/// <summary>
/// Manages a single long-lived <c>agent acp</c> process and its JSON-RPC connection.
/// Handles the initialize/authenticate handshake, session lifecycle, and incoming
/// agent→client callback dispatch (permissions, fs, terminal).
/// </summary>
internal sealed class AcpConnection : IAsyncDisposable
{
    private readonly CursorClientOptions _options;
    private readonly ILogger _logger;

    private Process? _process;
    private AcpTransport? _transport;
    private InitializeResult? _initResult;
    private bool _disposed;

    /// <summary>Whether the connection is established and ready for session operations.</summary>
    public bool IsConnected => _transport is not null && !(_process?.HasExited ?? true);

    /// <summary>The capabilities reported by the agent during initialization.</summary>
    public AgentCapabilities? AgentCapabilities => _initResult?.AgentCapabilities;

    /// <summary>The transport, for direct notification subscriptions.</summary>
    internal AcpTransport? Transport => _transport;

    public AcpConnection(CursorClientOptions options, ILogger logger)
    {
        _options = options;
        _logger = logger;
    }

    // ────────────────────────────────────────────────────────────────────────
    // Lifecycle
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Starts the <c>agent acp</c> process and performs the initialize + authenticate handshake.
    /// </summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (IsConnected) return;

        var cliPath = ProcessManager.ResolveCliPath(_options);

        var psi = new ProcessStartInfo
        {
            FileName = cliPath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        psi.ArgumentList.Add("acp");

        if (!string.IsNullOrEmpty(_options.Cwd))
            psi.WorkingDirectory = _options.Cwd;

        if (_options.CursorToken is { Length: > 0 } token)
            psi.EnvironmentVariables["CURSOR_API_KEY"] = token;

        if (_options.Environment is not null)
        {
            foreach (var kv in _options.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;
        }

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        _process.Start();

        var reader = _process.StandardOutput;
        var writer = _process.StandardInput;
        writer.AutoFlush = false; // we flush explicitly in the transport

        _transport = new AcpTransport(reader, writer, _logger);
        _transport.StartReading(cancellationToken);

        _logger.LogDebug("ACP process started (pid={Pid})", _process.Id);

        // Initialize handshake
        _initResult = await _transport.SendRequestAsync<InitializeResult>(
            "initialize",
            new InitializeParams
            {
                ProtocolVersion = 1,
                ClientInfo = new ClientInfo
                {
                    Name = "Cursor.SDK",
                    Version = typeof(AcpConnection).Assembly.GetName().Version?.ToString() ?? "0.1.0",
                },
                Capabilities = new ClientCapabilities(),
            },
            cancellationToken).ConfigureAwait(false);

        _logger.LogInformation("ACP initialized (protocol v{Version}, loadSession={LoadSession})",
            _initResult.ProtocolVersion,
            _initResult.AgentCapabilities?.LoadSession ?? false);

        // When CursorToken is set, prefer an api_key auth method; if none is advertised,
        // skip authenticate — CURSOR_API_KEY is already in the process environment and the
        // agent will authenticate implicitly without an interactive cursor_login flow.
        string? authMethodId;
        if (_options.CursorToken is { Length: > 0 })
        {
            authMethodId = _initResult.AuthMethods?
                .FirstOrDefault(m => m.Id.Equals("api_key", StringComparison.OrdinalIgnoreCase))
                ?.Id;
        }
        else
        {
            authMethodId = _initResult.AuthMethods?.FirstOrDefault()?.Id ?? "cursor_login";
        }

        if (authMethodId is not null)
        {
            await _transport.SendRequestAsync(
                "authenticate",
                new AuthenticateParams { MethodId = authMethodId },
                cancellationToken).ConfigureAwait(false);

            _logger.LogDebug("ACP authenticated via {Method}", authMethodId);
        }
        else
        {
            _logger.LogDebug("ACP skipping authenticate — using CURSOR_API_KEY from environment");
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Session operations
    // ────────────────────────────────────────────────────────────────────────

    /// <summary>Creates a new ACP session.</summary>
    public async Task<SessionNewResult> CreateSessionAsync(
        string cwd,
        List<AcpMcpServerConfig>? mcpServers = null,
        SystemMessageConfig? systemMessage = null,
        InfiniteSessionConfig? infiniteSessions = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();

        return await _transport!.SendRequestAsync<SessionNewResult>(
            "session/new",
            new SessionNewParams
            {
                Cwd = cwd,
                McpServers = mcpServers ?? [],
                SystemMessage = systemMessage,
                InfiniteSessions = infiniteSessions,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Resumes an existing ACP session.</summary>
    public async Task<SessionNewResult> LoadSessionAsync(
        string sessionId,
        string cwd,
        List<AcpMcpServerConfig>? mcpServers = null,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();

        return await _transport!.SendRequestAsync<SessionNewResult>(
            "session/load",
            new SessionLoadParams
            {
                SessionId = sessionId,
                Cwd = cwd,
                McpServers = mcpServers ?? [],
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets conversation history for a session.</summary>
    public async Task<SessionGetMessagesResult> GetMessagesAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();

        return await _transport!.SendRequestAsync<SessionGetMessagesResult>(
            "session/getMessages",
            new SessionGetMessagesParams { SessionId = sessionId },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a prompt and waits for the agent to finish (stop reason returned).</summary>
    public Task<SessionPromptResult> PromptAsync(
        string sessionId,
        string prompt,
        CancellationToken cancellationToken = default)
        => PromptAsync(sessionId, [new ContentBlock { Type = "text", Text = prompt }], cancellationToken);

    /// <summary>Sends a prompt with arbitrary content blocks (text, images) and waits for the agent to finish.</summary>
    public async Task<SessionPromptResult> PromptAsync(
        string sessionId,
        List<ContentBlock> blocks,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();

        return await _transport!.SendRequestAsync<SessionPromptResult>(
            "session/prompt",
            new SessionPromptParams
            {
                SessionId = sessionId,
                Prompt = blocks,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cancels an in-progress prompt.</summary>
    public async Task CancelAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        EnsureConnected();
        await _transport!.SendNotificationAsync(
            "session/cancel",
            new SessionCancelParams { SessionId = sessionId },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Retrieves cumulative usage metrics for a session.</summary>
#pragma warning disable CSDK001 // Experimental API
    public async Task<UsageGetMetricsResult> GetUsageMetricsAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();

        return await _transport!.SendRequestAsync<UsageGetMetricsResult>(
            "session/usage/getMetrics",
            new SessionUsageGetMetricsParams { SessionId = sessionId },
            cancellationToken).ConfigureAwait(false);
#pragma warning restore CSDK001
    }

    /// <summary>Sets a config option (e.g. model, mode) on a session.</summary>
    public async Task SetConfigOptionAsync(
        string sessionId,
        string optionId,
        string value,
        CancellationToken cancellationToken = default)
    {
        EnsureConnected();
        await _transport!.SendRequestAsync(
            "session/set_config_option",
            new SessionSetConfigOptionParams
            {
                SessionId = sessionId,
                OptionId = optionId,
                Value = value,
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the list of available models from the last session creation.</summary>
    public List<ModelInfo> GetModelsFromInit(SessionNewResult sessionResult)
    {
        if (sessionResult.Models?.AvailableModels is null) return [];

        return sessionResult.Models.AvailableModels
            .Select(m => ModelInfo.FromParts(m.ModelId, m.Name))
            .ToList();
    }

    // ────────────────────────────────────────────────────────────────────────
    // Disposal
    // ────────────────────────────────────────────────────────────────────────

    private void EnsureConnected()
    {
        if (!IsConnected)
            throw new InvalidOperationException("ACP connection is not established. Call ConnectAsync first.");
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_transport is not null)
            await _transport.DisposeAsync().ConfigureAwait(false);

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    try
                    {
                        _process.StandardInput.Close();
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                        await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    }
                    catch { /* timeout or error — kill */ }

                    if (!_process.HasExited)
                    {
                        try { _process.Kill(entireProcessTree: true); }
                        catch { }
                    }
                }
            }
            catch (InvalidOperationException) { /* process never started */ }

            _process.Dispose();
        }
    }
}
