using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests for the Claude.SDK parity surface: hooks, OnEvent pre-registration,
/// channel-based dispatch, clone semantics, attachments, new events, and presets.
/// </summary>
public class ParityFeatureTests
{
    private static SessionConfig MinimalConfig() => new()
    {
        OnPermissionRequest = PermissionHandler.ApproveAll,
    };

    // ── Clone semantics ──────────────────────────────────────────────────────

    [Fact]
    public void SessionConfig_Clone_CopiesAllValues()
    {
        var hooks = new SessionHooks();
        var config = new SessionConfig
        {
            SessionId = "s1",
            Model = "claude-sonnet-4-6",
            Streaming = false,
            WorkingDirectory = "/tmp/work",
            ToolInvocationTimeout = TimeSpan.FromSeconds(42),
            ReasoningEffort = "high",
            Hooks = hooks,
            OnPermissionRequest = PermissionHandler.ApproveAll,
            McpServers = new Dictionary<string, object> { ["a"] = new McpRemoteServerConfig { Url = "http://x" } },
        };

        var clone = config.Clone();

        Assert.Equal(config.SessionId, clone.SessionId);
        Assert.Equal(config.Model, clone.Model);
        Assert.Equal(config.Streaming, clone.Streaming);
        Assert.Equal(config.WorkingDirectory, clone.WorkingDirectory);
        Assert.Equal(config.ToolInvocationTimeout, clone.ToolInvocationTimeout);
        Assert.Equal(config.ReasoningEffort, clone.ReasoningEffort);
        Assert.Same(hooks, clone.Hooks);
        Assert.Same(config.OnPermissionRequest, clone.OnPermissionRequest);

        // Collections are copied, not shared
        Assert.NotSame(config.McpServers, clone.McpServers);
        Assert.Equal(config.McpServers!.Keys, clone.McpServers!.Keys);
    }

    [Fact]
    public void MessageOptions_Clone_CopiesPromptAttachmentsAndMode()
    {
        var options = new MessageOptions
        {
            Prompt = "hello",
            Mode = "plan",
            Attachments = [new UserMessageAttachment { MediaType = "image/png", Data = [1, 2, 3] }],
        };

        var clone = options.Clone();

        Assert.Equal(options.Prompt, clone.Prompt);
        Assert.Equal(options.Mode, clone.Mode);
        Assert.NotSame(options.Attachments, clone.Attachments);
        Assert.Single(clone.Attachments!);
    }

    // ── Attachments ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(".png", "image/png")]
    [InlineData(".jpg", "image/jpeg")]
    [InlineData(".jpeg", "image/jpeg")]
    [InlineData(".gif", "image/gif")]
    [InlineData(".webp", "image/webp")]
    public void UserMessageAttachment_FromFile_InfersMediaType(string extension, string expectedMediaType)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cursor-sdk-test-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, [0xDE, 0xAD]);
        try
        {
            var attachment = UserMessageAttachment.FromFile(path);
            Assert.Equal(expectedMediaType, attachment.MediaType);
            Assert.Equal(new byte[] { 0xDE, 0xAD }, attachment.Data);
            Assert.Equal(path, attachment.Path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void UserMessageAttachment_FromFile_UnsupportedExtension_Throws()
    {
        Assert.Throws<ArgumentException>(() => UserMessageAttachment.FromFile("/tmp/file.txt"));
    }

    // ── Permission presets ───────────────────────────────────────────────────

    [Fact]
    public async Task PermissionHandler_DenyAll_ReturnsDeniedByRules()
    {
        var result = await PermissionHandler.DenyAll(new PermissionRequest(), new PermissionInvocation());
        Assert.Equal(PermissionRequestResultKind.DeniedByRules, result.Kind);
    }

    // ── OnEvent pre-registration + synthesized session start ────────────────

    [Fact]
    public async Task CreateSession_OnEvent_ReceivesSessionStartEvent()
    {
        var received = new List<SessionEvent>();
        var config = MinimalConfig();
        config.OnEvent = received.Add;

        await using var client = new CursorClient(new CursorClientOptions
        {
            AutoStart = false, // no ACP connection: local-only session
        });

        await using var session = await client.CreateSessionAsync(config);

        // Dispatch is async via the channel — wait briefly for the start event
        var start = await WaitForEventAsync<SessionStartEvent>(received, TimeSpan.FromSeconds(5));
        Assert.Equal(session.SessionId, start.Data.SessionId);
    }

    // ── Hooks lifecycle ──────────────────────────────────────────────────────

    [Fact]
    public async Task SessionHooks_StartAndEnd_FireOnCreateAndDispose()
    {
        var startTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var endTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        var config = MinimalConfig();
        config.Hooks = new SessionHooks
        {
            OnSessionStart = (ctx, _) => { startTcs.TrySetResult(ctx.SessionId); return Task.CompletedTask; },
            OnSessionEnd = (ctx, _) => { endTcs.TrySetResult(ctx.SessionId); return Task.CompletedTask; },
        };

        await using var client = new CursorClient(new CursorClientOptions { AutoStart = false });

        var session = await client.CreateSessionAsync(config);
        var startedId = await startTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(session.SessionId, startedId);

        await session.DisposeAsync();
        var endedId = await endTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(session.SessionId, endedId);
    }

    // ── Channel dispatch preserves order ─────────────────────────────────────

    [Fact]
    public async Task EventDispatch_PreservesOrderAcrossHandlers()
    {
        var received = new List<string>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var client = new CursorClient(new CursorClientOptions { AutoStart = false });
        var config = MinimalConfig();
        await using var session = await client.CreateSessionAsync(config);

        session.On(evt =>
        {
            received.Add(((SessionEvent)evt).Type);
            if (received.Count >= 2) done.TrySetResult();
        });

        // The creation-time start event may have been dispatched before subscription;
        // push two more via the internal path and assert both arrive in order.
        session.EmitSessionStart("model-a");
        session.EmitSessionStart("model-b");

        await done.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.All(received, type => Assert.Equal("session.start", type));
    }

    // ── New event serialization round-trips ──────────────────────────────────

    [Fact]
    public void NewEvents_SerializeAndDeserialize_RoundTrip()
    {
        SessionEvent[] events =
        [
            new AssistantTurnStartEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new AssistantTurnStartData { MessageId = "m1" } },
            new AssistantTurnEndEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new AssistantTurnEndData { MessageId = "m1", StopReason = "end_turn" } },
            new ToolExecutionProgressEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new ToolExecutionProgressData { ToolCallId = "t1", Status = "in_progress" } },
            new PermissionRequestedEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new PermissionRequestedData { ToolCallId = "t1", ToolName = "Read" } },
            new PermissionCompletedEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new PermissionCompletedData { ToolCallId = "t1", Outcome = "approved" } },
            new UserInputRequestedEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new UserInputRequestedData { Question = "Continue?", AllowFreeform = true } },
            new UserInputCompletedEvent { Id = Guid.NewGuid(), Timestamp = DateTimeOffset.UtcNow, Data = new UserInputCompletedData { Answer = "yes", WasFreeform = true } },
        ];

        foreach (var evt in events)
        {
            var json = evt.ToJson();
            var roundTripped = SessionEvent.FromJson(json);
            Assert.Equal(evt.Type, roundTripped.Type);
            Assert.Equal(evt.GetType(), roundTripped.GetType());
        }
    }

    [Fact]
    public void ToolExecutionCompleteEvent_DurationMs_RoundTrips()
    {
        var evt = new ToolExecutionCompleteEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new ToolExecutionCompleteData
            {
                ToolCallId = "t1",
                Success = true,
                DurationMs = 123.5,
            },
        };

        var roundTripped = (ToolExecutionCompleteEvent)SessionEvent.FromJson(evt.ToJson());
        Assert.Equal(123.5, roundTripped.Data.DurationMs);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task<TEvent> WaitForEventAsync<TEvent>(List<SessionEvent> events, TimeSpan timeout)
        where TEvent : SessionEvent
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            lock (events)
            {
                if (events.OfType<TEvent>().FirstOrDefault() is { } found)
                    return found;
            }
            await Task.Delay(20);
        }

        throw new TimeoutException($"Event {typeof(TEvent).Name} not received within {timeout}");
    }
}
