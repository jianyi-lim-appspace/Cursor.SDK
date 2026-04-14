namespace Cursor.SDK;

/// <summary>Thrown when the Cursor CLI process exits unexpectedly.</summary>
public sealed class CursorAgentCrashedException : CursorException
{
    public int ExitCode { get; }
    public string? StdErr { get; }

    public CursorAgentCrashedException(int exitCode, string? stderr)
        : base($"Cursor CLI process exited with code {exitCode}. Stderr: {stderr}")
    {
        ExitCode = exitCode;
        StdErr = stderr;
    }
}
