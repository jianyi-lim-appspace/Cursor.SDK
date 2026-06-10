namespace Cursor.SDK;

/// <summary>Built-in permission handler helpers.</summary>
public static class PermissionHandler
{
    /// <summary>
    /// A <see cref="PermissionRequestHandler"/> that approves every tool call without prompting.
    /// Maps to the CLI's <c>--dangerously-skip-permissions</c> flag.
    /// </summary>
    public static PermissionRequestHandler ApproveAll { get; } = (_, _) =>
        Task.FromResult(new PermissionRequestResult { Kind = PermissionRequestResultKind.Approved });

    /// <summary>
    /// A <see cref="PermissionRequestHandler"/> that denies every tool call.
    /// Combine with <c>session.SetModeAsync("plan")</c> or <c>"ask"</c> for read-only sessions.
    /// </summary>
    public static PermissionRequestHandler DenyAll { get; } = (_, _) =>
        Task.FromResult(new PermissionRequestResult { Kind = PermissionRequestResultKind.DeniedByRules });
}
