using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests CursorClient lifecycle and configuration validation.
/// </summary>
public class CursorClientTests
{
    [Fact]
    public async Task Constructor_WithNoOptions_UsesDefaults()
    {
        await using var client = new CursorClient();
        // Should not throw
        Assert.NotNull(client);
    }

    [Fact]
    public void Constructor_WithCursorToken_SetsUseLoggedInUserFalse()
    {
        var options = new CursorClientOptions
        {
            CursorToken = "ghp_test_token",
            CliPath = "/nonexistent/path", // prevent actual CLI resolution
        };

        // UseLoggedInUser should be null before construction
        Assert.Null(options.UseLoggedInUser);

        var client = new CursorClient(options);

        // After construction, CursorToken should have set UseLoggedInUser to false
        Assert.False(options.UseLoggedInUser);
    }

    [Fact]
    public void Constructor_WithCursorTokenAndExplicitUseLoggedInUser_DoesNotOverride()
    {
        var options = new CursorClientOptions
        {
            CursorToken = "ghp_test_token",
            UseLoggedInUser = true, // explicitly set
        };

        var client = new CursorClient(options);

        // Should not be overridden since it was explicitly set
        Assert.True(options.UseLoggedInUser);
    }

    [Fact]
    public async Task CreateSessionAsync_WithoutOnPermissionRequest_ThrowsArgumentException()
    {
        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false
        });

        var config = new SessionConfig
        {
            // OnPermissionRequest deliberately omitted
        };

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => client.CreateSessionAsync(config));

        Assert.Contains("OnPermissionRequest", ex.Message);
    }

    [Fact]
    public async Task CreateSessionAsync_WithPermissionHandler_ReturnsSession()
    {
        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false,
            CliPath = "/fake/cli.js" // skip real path resolution
        });

        // Manually call StartAsync with a fake path to set _started
        // We can't actually start without the CLI, so we test what we can
        var config = new SessionConfig
        {
            OnPermissionRequest = PermissionHandler.ApproveAll,
            Model = "claude-sonnet-4-5"
        };

        // This will try to AutoStart which resolves the CLI — override AutoStart
        // to test session creation logic only
        var clientNoAutoStart = new CursorClient(new CursorClientOptions
        {
            AutoStart = false
        });

        // Without calling StartAsync, CreateSessionAsync should still work
        // because AutoStart=false means it won't try to auto-start
        await using var session = await clientNoAutoStart.CreateSessionAsync(config);

        Assert.NotNull(session);
        Assert.NotNull(session.SessionId);
        Assert.NotEmpty(session.SessionId);
    }

    [Fact]
    public async Task CreateSessionAsync_GeneratesSessionIdWhenNotProvided()
    {
        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false
        });

        var config = new SessionConfig
        {
            OnPermissionRequest = PermissionHandler.ApproveAll
        };

        await using var session = await client.CreateSessionAsync(config);

        Assert.NotNull(session.SessionId);
        Assert.NotEmpty(session.SessionId);
        // Should be a GUID (32 hex chars in N format)
        Assert.Equal(32, session.SessionId.Length);
    }

    [Fact]
    public async Task CreateSessionAsync_UsesProvidedSessionId()
    {
        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false
        });

        var expectedId = "my-custom-session-id";
        var config = new SessionConfig
        {
            SessionId = expectedId,
            OnPermissionRequest = PermissionHandler.ApproveAll
        };

        await using var session = await client.CreateSessionAsync(config);

        Assert.Equal(expectedId, session.SessionId);
    }

    [Fact]
    public async Task ListModelsAsync_ReturnsKnownModels()
    {
        // Use AutoStart=true with a fake CliPath so StartAsync resolves immediately.
        // OnListModels overrides the actual model-fetch logic so no CLI is needed.
        await using var clientWithModels = new CursorClient(new CursorClientOptions
        {
            AutoStart = true,
            CliPath = "/fake/cli.js", // prevents file-not-found during path resolution
            OnListModels = _ => Task.FromResult<IList<ModelInfo>>(
            [
                new ModelInfo { Id = "test-model", Name = "Test Model" }
            ])
        });

        // Trigger auto-start manually so we don't hit "Call StartAsync() first"
        await clientWithModels.StartAsync();

        var models = await clientWithModels.ListModelsAsync();

        Assert.Single(models);
        Assert.Equal("test-model", models[0].Id);
    }

    [Fact]
    public async Task DeleteSessionAsync_RemovesFromTrackedSessions()
    {
        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false
        });

        var config = new SessionConfig
        {
            SessionId = "to-delete",
            OnPermissionRequest = PermissionHandler.ApproveAll
        };

        await using var session = await client.CreateSessionAsync(config);

        // Tracked in-memory session (ListSessionsAsync scans ~/.cursor/chats on disk, not _sessions).
        Assert.NotNull(await client.GetSessionMetadataAsync("to-delete"));

        await client.DeleteSessionAsync("to-delete");

        Assert.Null(await client.GetSessionMetadataAsync("to-delete"));
    }

    [Fact]
    public async Task DisposeAsync_IdempotentMultipleCalls()
    {
        var client = new CursorClient(new CursorClientOptions { AutoStart = false });

        await client.DisposeAsync();
        await client.DisposeAsync(); // Should not throw
    }

    [Fact]
    public async Task DisposeAsync_ThrowsOnSubsequentOperations()
    {
        var client = new CursorClient(new CursorClientOptions { AutoStart = false });
        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => client.CreateSessionAsync(new SessionConfig
            {
                OnPermissionRequest = PermissionHandler.ApproveAll
            }));
    }
}
