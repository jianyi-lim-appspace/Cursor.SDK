namespace Cursor.SDK;

/// <summary>Base exception for all Cursor SDK errors.</summary>
public class CursorException : Exception
{
    public CursorException(string message) : base(message) { }
    public CursorException(string message, Exception inner) : base(message, inner) { }
}
