using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cursor.SDK.Protocol;

/// <summary>
/// Read-only NDJSON transport over the Cursor CLI process stdout.
/// The Cursor CLI handles all tool execution internally — no stdin writes are required.
/// </summary>
internal sealed class StreamJsonTransport : IAsyncDisposable
{
    private readonly ProcessManager _processManager;
    private readonly ILogger _logger;
    private static readonly JsonSerializerOptions _options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public StreamJsonTransport(ProcessManager processManager, ILogger logger)
    {
        _processManager = processManager;
        _logger = logger;
    }

    /// <summary>
    /// Reads all NDJSON messages from the CLI stdout until the stream ends.
    /// </summary>
    public async IAsyncEnumerable<StreamJsonMessage> ReadMessagesAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var reader = _processManager.StdoutReader
            ?? throw new InvalidOperationException("Process not started");

        while (!cancellationToken.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { yield break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Error reading from CLI stdout");
                yield break;
            }

            if (line is null) yield break; // stream closed
            if (string.IsNullOrWhiteSpace(line)) continue;

            StreamJsonMessage? message = null;
            try
            {
                _logger.LogDebug("CLI → {Line}", line);
                message = JsonSerializer.Deserialize<StreamJsonMessage>(line, _options);
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                _logger.LogDebug(ex, "Failed to deserialize CLI message: {Line}", line);
            }

            if (message is not null)
                yield return message;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _processManager.DisposeAsync().ConfigureAwait(false);
    }
}
