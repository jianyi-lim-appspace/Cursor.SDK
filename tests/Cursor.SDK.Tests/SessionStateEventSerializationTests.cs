using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests serialization/deserialization of session state events:
/// plan changes, mode changes, config updates, commands, info, title, warning, capabilities.
/// </summary>
public class SessionStateEventSerializationTests
{
    // ── SessionPlanChangedEvent ──────────────────────────────────────────────

    [Fact]
    public void Deserialize_SessionPlanChangedEvent_Create()
    {
        const string json = """
            {
              "type": "session.plan_changed",
              "id": "00000000-0000-0000-0000-000000000001",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "operation": "create",
                "content": "## Plan\n1. Read files\n2. Edit code",
                "title": "Refactor auth module",
                "id": "plan-001"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var plan = Assert.IsType<SessionPlanChangedEvent>(evt);
        Assert.Equal("session.plan_changed", plan.Type);
        Assert.Equal("create", plan.Data.Operation);
        Assert.Contains("Read files", plan.Data.Content);
        Assert.Equal("Refactor auth module", plan.Data.Title);
        Assert.Equal("plan-001", plan.Data.Id);
    }

    [Fact]
    public void Deserialize_SessionPlanChangedEvent_Delete()
    {
        const string json = """
            {
              "type": "session.plan_changed",
              "id": "00000000-0000-0000-0000-000000000002",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "operation": "delete"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var plan = Assert.IsType<SessionPlanChangedEvent>(evt);
        Assert.Equal("delete", plan.Data.Operation);
        Assert.Null(plan.Data.Content);
        Assert.Null(plan.Data.Title);
    }

    [Fact]
    public void RoundTrip_SessionPlanChangedEvent()
    {
        var original = new SessionPlanChangedEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new SessionPlanChangedData
            {
                Operation = "update",
                Content = "Updated plan",
                Title = "My Plan",
            },
        };

        var json = original.ToJson();
        var deserialized = SessionEvent.FromJson(json);

        var result = Assert.IsType<SessionPlanChangedEvent>(deserialized);
        Assert.Equal("update", result.Data.Operation);
        Assert.Equal("Updated plan", result.Data.Content);
    }

    // ── SessionModeChangedEvent ─────────────────────────────────────────────

    [Fact]
    public void Deserialize_SessionModeChangedEvent()
    {
        const string json = """
            {
              "type": "session.mode_changed",
              "id": "00000000-0000-0000-0000-000000000003",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "previousMode": "normal",
                "newMode": "plan",
                "modeName": "Plan Mode"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var mode = Assert.IsType<SessionModeChangedEvent>(evt);
        Assert.Equal("session.mode_changed", mode.Type);
        Assert.Equal("normal", mode.Data.PreviousMode);
        Assert.Equal("plan", mode.Data.NewMode);
        Assert.Equal("Plan Mode", mode.Data.ModeName);
    }

    [Fact]
    public void Deserialize_SessionModeChangedEvent_MinimalFields()
    {
        const string json = """
            {
              "type": "session.mode_changed",
              "id": "00000000-0000-0000-0000-000000000004",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "newMode": "ask"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var mode = Assert.IsType<SessionModeChangedEvent>(evt);
        Assert.Equal("ask", mode.Data.NewMode);
        Assert.Null(mode.Data.PreviousMode);
        Assert.Null(mode.Data.ModeName);
    }

    // ── ConfigOptionUpdateEvent ─────────────────────────────────────────────

    [Fact]
    public void Deserialize_ConfigOptionUpdateEvent()
    {
        const string json = """
            {
              "type": "config.option_update",
              "id": "00000000-0000-0000-0000-000000000005",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "configId": "model",
                "value": "gpt-4o",
                "name": "Model"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var config = Assert.IsType<ConfigOptionUpdateEvent>(evt);
        Assert.Equal("config.option_update", config.Type);
        Assert.Equal("model", config.Data.ConfigId);
        Assert.Equal("gpt-4o", config.Data.Value);
        Assert.Equal("Model", config.Data.Name);
    }

    // ── CommandsChangedEvent ────────────────────────────────────────────────

    [Fact]
    public void Deserialize_CommandsChangedEvent()
    {
        const string json = """
            {
              "type": "commands.changed",
              "id": "00000000-0000-0000-0000-000000000006",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "commands": [
                  { "name": "/commit", "description": "Create a git commit" },
                  { "name": "/review" },
                  { "name": "/help", "description": "Show help" }
                ]
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var cmds = Assert.IsType<CommandsChangedEvent>(evt);
        Assert.Equal("commands.changed", cmds.Type);
        Assert.Equal(3, cmds.Data.Commands.Length);
        Assert.Equal("/commit", cmds.Data.Commands[0].Name);
        Assert.Equal("Create a git commit", cmds.Data.Commands[0].Description);
        Assert.Equal("/review", cmds.Data.Commands[1].Name);
        Assert.Null(cmds.Data.Commands[1].Description);
    }

    [Fact]
    public void Deserialize_CommandsChangedEvent_EmptyList()
    {
        const string json = """
            {
              "type": "commands.changed",
              "id": "00000000-0000-0000-0000-000000000007",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "commands": []
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var cmds = Assert.IsType<CommandsChangedEvent>(evt);
        Assert.Empty(cmds.Data.Commands);
    }

    // ── SessionInfoEvent ────────────────────────────────────────────────────

    [Fact]
    public void Deserialize_SessionInfoEvent()
    {
        const string json = """
            {
              "type": "session.info",
              "id": "00000000-0000-0000-0000-000000000008",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "infoType": "status",
                "message": "Agent is ready",
                "url": "https://example.com/docs"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var info = Assert.IsType<SessionInfoEvent>(evt);
        Assert.Equal("session.info", info.Type);
        Assert.Equal("status", info.Data.InfoType);
        Assert.Equal("Agent is ready", info.Data.Message);
        Assert.Equal("https://example.com/docs", info.Data.Url);
    }

    // ── SessionTitleChangedEvent ────────────────────────────────────────────

    [Fact]
    public void Deserialize_SessionTitleChangedEvent()
    {
        const string json = """
            {
              "type": "session.title_changed",
              "id": "00000000-0000-0000-0000-000000000009",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "title": "Refactoring auth middleware"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var title = Assert.IsType<SessionTitleChangedEvent>(evt);
        Assert.Equal("session.title_changed", title.Type);
        Assert.Equal("Refactoring auth middleware", title.Data.Title);
    }

    // ── SessionWarningEvent ─────────────────────────────────────────────────

    [Fact]
    public void Deserialize_SessionWarningEvent()
    {
        const string json = """
            {
              "type": "session.warning",
              "id": "00000000-0000-0000-0000-00000000000a",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "warningType": "context_window",
                "message": "Context window is 80% full",
                "url": "https://docs.example.com/compaction"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var warning = Assert.IsType<SessionWarningEvent>(evt);
        Assert.Equal("session.warning", warning.Type);
        Assert.Equal("context_window", warning.Data.WarningType);
        Assert.Equal("Context window is 80% full", warning.Data.Message);
        Assert.Equal("https://docs.example.com/compaction", warning.Data.Url);
    }

    [Fact]
    public void Deserialize_SessionWarningEvent_NoUrl()
    {
        const string json = """
            {
              "type": "session.warning",
              "id": "00000000-0000-0000-0000-00000000000b",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "warningType": "rate_limit",
                "message": "Approaching rate limit"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var warning = Assert.IsType<SessionWarningEvent>(evt);
        Assert.Null(warning.Data.Url);
    }

    // ── CapabilitiesChangedEvent ────────────────────────────────────────────

    [Fact]
    public void Deserialize_CapabilitiesChangedEvent()
    {
        const string json = """
            {
              "type": "capabilities.changed",
              "id": "00000000-0000-0000-0000-00000000000c",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "ui": {
                  "elicitation": true
                }
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var caps = Assert.IsType<CapabilitiesChangedEvent>(evt);
        Assert.Equal("capabilities.changed", caps.Type);
        Assert.NotNull(caps.Data.Ui);
        Assert.True(caps.Data.Ui!.Elicitation);
    }

    [Fact]
    public void Deserialize_CapabilitiesChangedEvent_NoUi()
    {
        const string json = """
            {
              "type": "capabilities.changed",
              "id": "00000000-0000-0000-0000-00000000000d",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {}
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var caps = Assert.IsType<CapabilitiesChangedEvent>(evt);
        Assert.Null(caps.Data.Ui);
    }
}
