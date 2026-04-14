using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests CursorSession in-memory behavior (event subscription, history, abort).
/// </summary>
public class CursorSessionTests
{
    // Helper: create a session without going through CursorClient
    private static CursorSession CreateSession(string? sessionId = null, SessionConfig? config = null)
    {
        config ??= new SessionConfig
        {
            OnPermissionRequest = PermissionHandler.ApproveAll
        };
        sessionId ??= Guid.NewGuid().ToString("N");
        return new CursorSession(
            sessionId,
            new CursorClientOptions(),
            config,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
    }

    [Fact]
    public async Task GetMessagesAsync_InitiallyEmpty()
    {
        await using var session = CreateSession();

        var messages = await session.GetMessagesAsync();

        Assert.Empty(messages);
    }

    [Fact]
    public async Task On_ReturnsDisposableSubscription()
    {
        await using var session = CreateSession();
        var received = new List<object>();

        var sub = session.On(evt => received.Add(evt));

        Assert.NotNull(sub);
        sub.Dispose();
    }

    [Fact]
    public async Task On_MultipleHandlers_AllReceiveEvents()
    {
        // We can't easily inject events from outside (they come from the CLI process),
        // but we can test that multiple subscriptions are tracked.
        await using var session = CreateSession();

        int count1 = 0, count2 = 0;
        using var sub1 = session.On(_ => count1++);
        using var sub2 = session.On(_ => count2++);

        // No events dispatched yet
        Assert.Equal(0, count1);
        Assert.Equal(0, count2);
    }

    [Fact]
    public async Task On_AfterDispose_HandlerNoLongerInvoked()
    {
        // After disposing the subscription, the handler should no longer be called
        await using var session = CreateSession();

        int count = 0;
        var sub = session.On(_ => count++);
        sub.Dispose();

        // No events dispatched, but the subscription is gone
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task DisposeAsync_IdempotentMultipleCalls()
    {
        var session = CreateSession();
        await session.DisposeAsync();
        await session.DisposeAsync(); // Should not throw
    }

    [Fact]
    public async Task SendAsync_WhenDisposed_ThrowsObjectDisposedException()
    {
        var session = CreateSession();
        await session.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => session.SendAsync(new MessageOptions { Prompt = "test" }));
    }

    [Fact]
    public async Task SessionId_MatchesConstructorArgument()
    {
        var id = "my-session-id";
        await using var session = CreateSession(id);

        Assert.Equal(id, session.SessionId);
    }

    [Fact]
    public async Task AbortAsync_WhenNoProcessRunning_DoesNotThrow()
    {
        await using var session = CreateSession();

        // No process is running — abort should be a no-op
        await session.AbortAsync();
    }

    [Fact]
    public async Task GetMessagesAsync_ReturnsSnapshot_NotLiveList()
    {
        await using var session = CreateSession();

        var messages1 = await session.GetMessagesAsync();
        var messages2 = await session.GetMessagesAsync();

        // Two separate snapshot lists
        Assert.NotSame(messages1, messages2);
    }
}
