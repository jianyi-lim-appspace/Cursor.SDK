namespace Cursor.SDK;

/// <summary>Thrown for session-level errors (e.g., model errors, context limit exceeded).</summary>
public sealed class CursorSessionException : CursorException
{
    public string? ErrorType { get; }

    public CursorSessionException(string message, string? errorType = null)
        : base(message)
    {
        ErrorType = errorType;
    }
}
