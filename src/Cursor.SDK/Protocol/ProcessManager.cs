using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK.Protocol;

/// <summary>
/// Spawns and manages a single Cursor CLI process for one turn invocation.
/// Each <see cref="CursorSession.SendAsync"/> call creates a new <see cref="ProcessManager"/> instance.
/// </summary>
internal sealed class ProcessManager : IAsyncDisposable
{
    private const string DefaultAgentBinary = "agent";
    private static readonly string DefaultAgentPath =
        Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
            ".local", "bin", "agent");

    private Process? _process;
    private readonly ILogger _logger;
    private readonly StringBuilder _stderrBuffer = new();
    private volatile bool _disposed;

    internal ProcessManager(ILogger logger)
    {
        _logger = logger;
    }

    public StreamWriter? StdinWriter { get; private set; }
    public StreamReader? StdoutReader { get; private set; }

    /// <summary>Resolves the Cursor CLI agent binary path from options, env var, or default installation.</summary>
    internal static string ResolveCliPath(CursorClientOptions options)
    {
        if (!string.IsNullOrEmpty(options.CliPath))
            return options.CliPath!;

        var envPath = System.Environment.GetEnvironmentVariable("CURSOR_AGENT_PATH");
        if (!string.IsNullOrEmpty(envPath))
            return envPath!;

        if (File.Exists(DefaultAgentPath))
            return DefaultAgentPath;

        // Fall back to binary name resolved from PATH
        return DefaultAgentBinary;
    }

    /// <summary>Builds the argument list for the Cursor CLI invocation.</summary>
    internal static List<string> BuildArguments(
        string prompt,
        SessionConfig config,
        string sessionId,
        bool approveAll)
    {
        var args = new List<string>();

        args.Add("--output-format");
        args.Add("stream-json");

        // Required for headless/non-interactive operation
        args.Add("--trust");

        // All turns (new and continuation) use --resume <sessionId>.
        // The CLI creates a fresh session if the ID is unknown, or resumes it if known.
        args.Add("--resume");
        args.Add(sessionId);

        if (approveAll)
            args.Add("--force"); // skip permission prompts

        if (!string.IsNullOrEmpty(config.Model))
        {
            args.Add("--model");
            args.Add(config.Model);
        }

        // Emit partial assistant messages with timestamp_ms during generation
        args.Add("--stream-partial-output");

        // Prompt is the last argument
        args.Add(prompt);

        return args;
    }

    /// <summary>Starts the Cursor CLI process and wires up stdio.</summary>
    public Task StartAsync(
        CursorClientOptions options,
        string prompt,
        SessionConfig config,
        string sessionId,
        bool approveAll,
        CancellationToken cancellationToken = default)
    {
        var cliPath = ResolveCliPath(options);
        var args = BuildArguments(prompt, config, sessionId, approveAll);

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

        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        // Working directory
        if (!string.IsNullOrEmpty(options.Cwd))
            psi.WorkingDirectory = options.Cwd;

        // Auth: set CURSOR_API_KEY when a token is provided
        if (options.CursorToken is { Length: > 0 } token)
            psi.EnvironmentVariables["CURSOR_API_KEY"] = token;

        if (options.Environment is not null)
        {
            foreach (var kv in options.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;
        }

        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };

        _process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                _stderrBuffer.AppendLine(e.Data);
        };

        _logger.LogDebug("Starting Cursor CLI: {Executable} {Args}",
            cliPath, string.Join(" ", args));

        _process.Start();
        _process.BeginErrorReadLine();

        StdinWriter = _process.StandardInput;
        StdoutReader = _process.StandardOutput;

        return Task.CompletedTask;
    }

    public bool HasExited => _process?.HasExited ?? true;
    public int? ExitCode => _process?.HasExited == true ? _process.ExitCode : null;
    public string StdErr => _stderrBuffer.ToString();

    /// <summary>Gracefully terminates the process: closes stdin, waits, then kills if needed.</summary>
    public async Task KillAsync(CancellationToken cancellationToken = default)
    {
        if (_process is null || _process.HasExited) return;

        try
        {
            _process.StandardInput.Close();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            await _process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { /* timed out — kill below */ }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Exception during graceful CLI shutdown");
        }

        if (!_process.HasExited)
        {
            try { _process.Kill(entireProcessTree: true); }
            catch (Exception ex) { _logger.LogDebug(ex, "Exception killing CLI process"); }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await KillAsync(CancellationToken.None).ConfigureAwait(false);
        _process?.Dispose();
    }

    // ────────────────────────────────────────────────────────────────────────
    // Model listing
    // ────────────────────────────────────────────────────────────────────────

    private static readonly Regex AnsiEscapeRegex =
        new(@"\x1B\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

    /// <summary>
    /// Runs <c>agent --list-models</c> and returns the parsed model list.
    /// </summary>
    internal static async Task<List<ModelInfo>> ListModelsAsync(
        CursorClientOptions options,
        CancellationToken cancellationToken = default)
    {
        var cliPath = ResolveCliPath(options);

        var psi = new ProcessStartInfo
        {
            FileName = cliPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("--list-models");

        if (options.CursorToken is { Length: > 0 } token)
            psi.EnvironmentVariables["CURSOR_API_KEY"] = token;

        if (options.Environment is not null)
            foreach (var kv in options.Environment)
                psi.EnvironmentVariables[kv.Key] = kv.Value;

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdout = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        return ParseModels(stdout);
    }

    internal static List<ModelInfo> ParseModels(string raw)
    {
        var models = new List<ModelInfo>();

        foreach (var line in raw.Split('\n'))
        {
            // Strip ANSI escape sequences
            var clean = AnsiEscapeRegex.Replace(line, "").Trim();

            // Skip blank lines, the header, and the tip
            if (clean.Length == 0 ||
                clean.StartsWith("Available models", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("Tip:", StringComparison.OrdinalIgnoreCase) ||
                clean.StartsWith("Loading", StringComparison.OrdinalIgnoreCase))
                continue;

            // Format: "<id> - <name>  (optional tag)". Trimming the line first turns
            // "id - " into "id -", so " - " is no longer found — handle terminal " -".
            string id;
            string namePart;
            var dashIdx = clean.IndexOf(" - ", StringComparison.Ordinal);
            if (dashIdx >= 0)
            {
                id = clean[..dashIdx].Trim();
                namePart = clean[(dashIdx + 3)..].Trim();
            }
            else if (clean.EndsWith(" -", StringComparison.Ordinal))
            {
                id = clean[..^2].Trim();
                namePart = string.Empty;
            }
            else
                continue;

            // Strip trailing tags like "(default)" or "(current)"
            var parenIdx = namePart.LastIndexOf('(');
            if (parenIdx > 0)
                namePart = namePart[..parenIdx].Trim();

            if (id.Length > 0)
                models.Add(ModelInfo.FromParts(id, namePart));
        }

        return models;
    }
}
