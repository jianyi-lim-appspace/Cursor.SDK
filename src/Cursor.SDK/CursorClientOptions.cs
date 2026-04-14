using Microsoft.Extensions.Logging;

namespace Cursor.SDK;

/// <summary>Configuration options for <see cref="CursorClient"/>.</summary>
public class CursorClientOptions
{
    /// <summary>
    /// Path to the Cursor CLI agent binary (<c>agent</c> / <c>cursor-agent</c>).
    /// Defaults to <c>~/.local/bin/agent</c> if it exists, otherwise resolves from PATH.
    /// Can also be set via the <c>CURSOR_AGENT_PATH</c> environment variable.
    /// </summary>
    public string? CliPath { get; set; }

    /// <summary>Working directory for CLI processes.</summary>
    public string? Cwd { get; set; }

    /// <summary>
    /// Authentication token for the Cursor AI service.
    /// When set, this bypasses the logged-in user credentials.
    /// </summary>
    public string? CursorToken { get; set; }

    /// <summary>
    /// Whether to use the logged-in user credentials for authentication (default: true).
    /// Automatically set to false when <see cref="CursorToken"/> is provided.
    /// </summary>
    public bool? UseLoggedInUser { get; set; }

    /// <summary>Additional environment variables passed to each CLI process.</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; set; }

    /// <summary>Logger for SDK diagnostic output.</summary>
    public ILogger? Logger { get; set; }

    /// <summary>
    /// Whether to automatically validate the CLI on <see cref="CursorClient.StartAsync"/> (default: true).
    /// </summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>Custom handler for listing available models.</summary>
    public Func<CancellationToken, Task<IList<ModelInfo>>>? OnListModels { get; set; }
}
