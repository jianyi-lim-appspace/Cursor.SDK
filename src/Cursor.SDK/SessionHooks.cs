namespace Cursor.SDK;

/// <summary>
/// Lifecycle hooks for a <see cref="CursorSession"/>, aligned with the Copilot/Claude SDK
/// <c>SessionHooks</c> contract. Attach via <see cref="SessionConfig.Hooks"/>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="OnPreToolUse"/> and <see cref="OnPostToolUse"/> are observational —
/// they cannot reject or rewrite tool calls. Use
/// <see cref="SessionConfig.OnPermissionRequest"/> to approve or deny tool execution.
/// </para>
/// </remarks>
public sealed class SessionHooks
{
    /// <summary>Called when a tool execution starts. Observational only (fire-and-forget).</summary>
    public Func<PreToolUseContext, CancellationToken, Task>? OnPreToolUse { get; set; }

    /// <summary>Called when a tool execution completes, with duration and result/error.</summary>
    public Func<PostToolUseContext, CancellationToken, Task>? OnPostToolUse { get; set; }

    /// <summary>
    /// Called before a prompt is sent. Return a non-null string to replace the prompt,
    /// or null to send it unchanged.
    /// </summary>
    public Func<UserPromptSubmittedContext, CancellationToken, Task<string?>>? OnUserPromptSubmitted { get; set; }

    /// <summary>Called once when the session is created (fire-and-forget).</summary>
    public Func<SessionLifecycleContext, CancellationToken, Task>? OnSessionStart { get; set; }

    /// <summary>Called when the session is disposed, before resources are released.</summary>
    public Func<SessionLifecycleContext, CancellationToken, Task>? OnSessionEnd { get; set; }

    /// <summary>
    /// Called when a session error occurs. Return <see cref="ErrorStrategy.Skip"/> to suppress
    /// the <see cref="SessionErrorEvent"/>, or <see cref="ErrorStrategy.Propagate"/> (or null)
    /// to dispatch it normally.
    /// </summary>
    public Func<SessionErrorContext, CancellationToken, Task<ErrorStrategy?>>? OnErrorOccurred { get; set; }
}

/// <summary>Context passed to <see cref="SessionHooks.OnPreToolUse"/>.</summary>
public sealed class PreToolUseContext
{
    public string SessionId { get; init; } = string.Empty;
    public string ToolCallId { get; init; } = string.Empty;
    public string ToolName { get; init; } = string.Empty;
    public object? Arguments { get; init; }
}

/// <summary>Context passed to <see cref="SessionHooks.OnPostToolUse"/>.</summary>
public sealed class PostToolUseContext
{
    public string SessionId { get; init; } = string.Empty;
    public string ToolCallId { get; init; } = string.Empty;
    public string? ToolName { get; init; }
    public bool Success { get; init; }
    public double? DurationMs { get; init; }
    public string? Result { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>Context passed to <see cref="SessionHooks.OnUserPromptSubmitted"/>.</summary>
public sealed class UserPromptSubmittedContext
{
    public string SessionId { get; init; } = string.Empty;
    public string Prompt { get; init; } = string.Empty;
}

/// <summary>Context passed to <see cref="SessionHooks.OnSessionStart"/> and <see cref="SessionHooks.OnSessionEnd"/>.</summary>
public sealed class SessionLifecycleContext
{
    public string SessionId { get; init; } = string.Empty;
}

/// <summary>Context passed to <see cref="SessionHooks.OnErrorOccurred"/>.</summary>
public sealed class SessionErrorContext
{
    public string SessionId { get; init; } = string.Empty;
    public string ErrorType { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public Exception? Exception { get; init; }
}

/// <summary>How to proceed after <see cref="SessionHooks.OnErrorOccurred"/>.</summary>
public enum ErrorStrategy
{
    /// <summary>Dispatch the error event normally.</summary>
    Propagate,

    /// <summary>Suppress the error event.</summary>
    Skip,
}
