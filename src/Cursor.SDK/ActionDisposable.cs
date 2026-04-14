namespace Cursor.SDK;

/// <summary>An <see cref="IDisposable"/> that invokes an action exactly once when disposed.</summary>
internal sealed class ActionDisposable : IDisposable
{
    private Action? _action;

    public ActionDisposable(Action action) => _action = action;

    public void Dispose()
    {
        var action = Interlocked.Exchange(ref _action, null);
        action?.Invoke();
    }
}
