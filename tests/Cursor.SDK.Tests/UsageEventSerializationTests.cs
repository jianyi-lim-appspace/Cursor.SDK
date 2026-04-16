using System.Text.Json;
using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests serialization/deserialization of usage-related events and types
/// added for parity with the Copilot SDK.
/// </summary>
public class UsageEventSerializationTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    // ── AssistantUsageEvent ─────────────────────────────────────────────────

    [Fact]
    public void Deserialize_AssistantUsageEvent_AllFields()
    {
        const string json = """
            {
              "type": "assistant.usage",
              "id": "00000000-0000-0000-0000-000000000001",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "model": "gpt-4o",
                "inputTokens": 1500,
                "outputTokens": 300,
                "cacheReadTokens": 500,
                "cacheWriteTokens": 200,
                "reasoningTokens": 50,
                "cost": 0.75,
                "duration": 3200.5,
                "ttftMs": 150.3,
                "interTokenLatencyMs": 12.1,
                "initiator": "sub-agent",
                "apiCallId": "chatcmpl-abc123",
                "providerCallId": "req-xyz",
                "parentToolCallId": "tc-001",
                "reasoningEffort": "high"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var usage = Assert.IsType<AssistantUsageEvent>(evt);
        Assert.Equal("assistant.usage", usage.Type);
        Assert.Equal("gpt-4o", usage.Data.Model);
        Assert.Equal(1500, usage.Data.InputTokens);
        Assert.Equal(300, usage.Data.OutputTokens);
        Assert.Equal(500, usage.Data.CacheReadTokens);
        Assert.Equal(200, usage.Data.CacheWriteTokens);
        Assert.Equal(50, usage.Data.ReasoningTokens);
        Assert.Equal(0.75, usage.Data.Cost);
        Assert.Equal(3200.5, usage.Data.Duration);
        Assert.Equal(150.3, usage.Data.TtftMs);
        Assert.Equal(12.1, usage.Data.InterTokenLatencyMs);
        Assert.Equal("sub-agent", usage.Data.Initiator);
        Assert.Equal("chatcmpl-abc123", usage.Data.ApiCallId);
        Assert.Equal("req-xyz", usage.Data.ProviderCallId);
        Assert.Equal("tc-001", usage.Data.ParentToolCallId);
        Assert.Equal("high", usage.Data.ReasoningEffort);
    }

    [Fact]
    public void Deserialize_AssistantUsageEvent_MinimalFields()
    {
        const string json = """
            {
              "type": "assistant.usage",
              "id": "00000000-0000-0000-0000-000000000002",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "model": "claude-sonnet-4-6"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var usage = Assert.IsType<AssistantUsageEvent>(evt);
        Assert.Equal("claude-sonnet-4-6", usage.Data.Model);
        Assert.Null(usage.Data.InputTokens);
        Assert.Null(usage.Data.OutputTokens);
        Assert.Null(usage.Data.Cost);
        Assert.Null(usage.Data.Initiator);
    }

    [Fact]
    public void Deserialize_AssistantUsageEvent_WithCopilotUsage()
    {
        const string json = """
            {
              "type": "assistant.usage",
              "id": "00000000-0000-0000-0000-000000000003",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "model": "gpt-4o",
                "copilotUsage": {
                  "tokenDetails": [
                    { "batchSize": 1000, "costPerBatch": 0.01, "tokenCount": 1500, "tokenType": "input" },
                    { "batchSize": 1000, "costPerBatch": 0.03, "tokenCount": 300, "tokenType": "output" }
                  ],
                  "totalNanoAiu": 42000000
                }
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var usage = Assert.IsType<AssistantUsageEvent>(evt);
        Assert.NotNull(usage.Data.CopilotUsage);
        Assert.Equal(42000000, usage.Data.CopilotUsage!.TotalNanoAiu);
        Assert.Equal(2, usage.Data.CopilotUsage.TokenDetails.Length);
        Assert.Equal("input", usage.Data.CopilotUsage.TokenDetails[0].TokenType);
        Assert.Equal(1500, usage.Data.CopilotUsage.TokenDetails[0].TokenCount);
        Assert.Equal("output", usage.Data.CopilotUsage.TokenDetails[1].TokenType);
    }

    [Fact]
    public void RoundTrip_AssistantUsageEvent()
    {
        var original = new AssistantUsageEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = DateTimeOffset.UtcNow,
            Data = new AssistantUsageData
            {
                Model = "gpt-4o",
                InputTokens = 1000,
                OutputTokens = 200,
                Cost = 0.5,
                Duration = 2500,
                ReasoningEffort = "medium",
            },
        };

        var json = original.ToJson();
        var deserialized = SessionEvent.FromJson(json);

        var result = Assert.IsType<AssistantUsageEvent>(deserialized);
        Assert.Equal(original.Id, result.Id);
        Assert.Equal("gpt-4o", result.Data.Model);
        Assert.Equal(1000, result.Data.InputTokens);
        Assert.Equal(200, result.Data.OutputTokens);
        Assert.Equal(0.5, result.Data.Cost);
        Assert.Equal(2500, result.Data.Duration);
        Assert.Equal("medium", result.Data.ReasoningEffort);
    }

    // ── SessionUsageInfoEvent (new fields) ──────────────────────────────────

    [Fact]
    public void Deserialize_SessionUsageInfoEvent_WithNewFields()
    {
        const string json = """
            {
              "type": "session.usage_info",
              "id": "00000000-0000-0000-0000-000000000004",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "tokenLimit": 128000,
                "currentTokens": 5000,
                "messagesLength": 10,
                "systemTokens": 1200,
                "conversationTokens": 3500,
                "toolDefinitionsTokens": 300,
                "isInitial": true
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var usage = Assert.IsType<SessionUsageInfoEvent>(evt);
        Assert.Equal(128000, usage.Data.TokenLimit);
        Assert.Equal(5000, usage.Data.CurrentTokens);
        Assert.Equal(10, usage.Data.MessagesLength);
        Assert.Equal(1200, usage.Data.SystemTokens);
        Assert.Equal(3500, usage.Data.ConversationTokens);
        Assert.Equal(300, usage.Data.ToolDefinitionsTokens);
        Assert.True(usage.Data.IsInitial);
    }

    [Fact]
    public void Deserialize_SessionUsageInfoEvent_NewFieldsAbsent_DefaultsToNull()
    {
        const string json = """
            {
              "type": "session.usage_info",
              "id": "00000000-0000-0000-0000-000000000005",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "tokenLimit": 128000,
                "currentTokens": 5000,
                "messagesLength": 10
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var usage = Assert.IsType<SessionUsageInfoEvent>(evt);
        Assert.Null(usage.Data.ToolDefinitionsTokens);
        Assert.Null(usage.Data.IsInitial);
    }

    // ── SessionCompactionStartEvent (new field) ─────────────────────────────

    [Fact]
    public void Deserialize_SessionCompactionStartEvent_WithToolDefinitionsTokens()
    {
        const string json = """
            {
              "type": "session.compaction_start",
              "id": "00000000-0000-0000-0000-000000000006",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "systemTokens": 1200,
                "conversationTokens": 45000,
                "toolDefinitionsTokens": 800
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var start = Assert.IsType<SessionCompactionStartEvent>(evt);
        Assert.Equal(1200, start.Data.SystemTokens);
        Assert.Equal(45000, start.Data.ConversationTokens);
        Assert.Equal(800, start.Data.ToolDefinitionsTokens);
    }

    // ── SessionCompactionCompleteEvent (many new fields) ────────────────────

    [Fact]
    public void Deserialize_SessionCompactionCompleteEvent_AllNewFields()
    {
        const string json = """
            {
              "type": "session.compaction_complete",
              "id": "00000000-0000-0000-0000-000000000007",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "success": true,
                "preCompactionTokens": 90000,
                "postCompactionTokens": 30000,
                "preCompactionMessagesLength": 50,
                "messagesRemoved": 35,
                "tokensRemoved": 60000,
                "summaryContent": "User worked on refactoring auth module...",
                "checkpointNumber": 3,
                "checkpointPath": "/tmp/checkpoints/3.json",
                "compactionTokensUsed": {
                  "input": 5000,
                  "output": 1200,
                  "cachedInput": 3000
                },
                "requestId": "req-compact-123",
                "systemTokens": 1200,
                "conversationTokens": 28000,
                "toolDefinitionsTokens": 800
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var complete = Assert.IsType<SessionCompactionCompleteEvent>(evt);
        Assert.True(complete.Data.Success);
        Assert.Equal(90000, complete.Data.PreCompactionTokens);
        Assert.Equal(30000, complete.Data.PostCompactionTokens);
        Assert.Equal(50, complete.Data.PreCompactionMessagesLength);
        Assert.Equal(35, complete.Data.MessagesRemoved);
        Assert.Equal(60000, complete.Data.TokensRemoved);
        Assert.Equal("User worked on refactoring auth module...", complete.Data.SummaryContent);
        Assert.Equal(3, complete.Data.CheckpointNumber);
        Assert.Equal("/tmp/checkpoints/3.json", complete.Data.CheckpointPath);
        Assert.NotNull(complete.Data.CompactionTokensUsed);
        Assert.Equal(5000, complete.Data.CompactionTokensUsed!.Input);
        Assert.Equal(1200, complete.Data.CompactionTokensUsed.Output);
        Assert.Equal(3000, complete.Data.CompactionTokensUsed.CachedInput);
        Assert.Equal("req-compact-123", complete.Data.RequestId);
        Assert.Equal(1200, complete.Data.SystemTokens);
        Assert.Equal(28000, complete.Data.ConversationTokens);
        Assert.Equal(800, complete.Data.ToolDefinitionsTokens);
    }

    [Fact]
    public void Deserialize_SessionCompactionCompleteEvent_NewFieldsAbsent()
    {
        const string json = """
            {
              "type": "session.compaction_complete",
              "id": "00000000-0000-0000-0000-000000000008",
              "timestamp": "2026-04-16T00:00:00+00:00",
              "data": {
                "success": true,
                "preCompactionTokens": 90000,
                "postCompactionTokens": 30000,
                "summaryContent": "summary"
              }
            }
            """;

        var evt = SessionEvent.FromJson(json);

        var complete = Assert.IsType<SessionCompactionCompleteEvent>(evt);
        Assert.True(complete.Data.Success);
        Assert.Null(complete.Data.PreCompactionMessagesLength);
        Assert.Null(complete.Data.MessagesRemoved);
        Assert.Null(complete.Data.TokensRemoved);
        Assert.Null(complete.Data.CheckpointNumber);
        Assert.Null(complete.Data.CheckpointPath);
        Assert.Null(complete.Data.CompactionTokensUsed);
        Assert.Null(complete.Data.RequestId);
        Assert.Null(complete.Data.SystemTokens);
        Assert.Null(complete.Data.ConversationTokens);
        Assert.Null(complete.Data.ToolDefinitionsTokens);
    }

    // ── UsageGetMetricsResult ───────────────────────────────────────────────

    [Fact]
    #pragma warning disable CSDK001
    public void Deserialize_UsageGetMetricsResult_AllFields()
    {
        const string json = """
            {
              "totalPremiumRequestCost": 2.5,
              "totalUserRequests": 15,
              "totalApiDurationMs": 45000,
              "sessionStartTime": 1713225600000,
              "codeChanges": {
                "linesAdded": 120,
                "linesRemoved": 30,
                "filesModifiedCount": 5
              },
              "modelMetrics": {
                "gpt-4o": {
                  "requests": {
                    "count": 10,
                    "cost": 1.5
                  },
                  "usage": {
                    "inputTokens": 50000,
                    "outputTokens": 5000,
                    "cacheReadTokens": 20000,
                    "cacheWriteTokens": 10000,
                    "reasoningTokens": 1000
                  }
                }
              },
              "currentModel": "gpt-4o",
              "lastCallInputTokens": 3000,
              "lastCallOutputTokens": 500
            }
            """;

        var result = JsonSerializer.Deserialize<UsageGetMetricsResult>(json, Options);

        Assert.NotNull(result);
        Assert.Equal(2.5, result!.TotalPremiumRequestCost);
        Assert.Equal(15, result.TotalUserRequests);
        Assert.Equal(TimeSpan.FromMilliseconds(45000), result.TotalApiDurationMs);
        Assert.Equal(1713225600000L, result.SessionStartTime);

        Assert.Equal(120, result.CodeChanges.LinesAdded);
        Assert.Equal(30, result.CodeChanges.LinesRemoved);
        Assert.Equal(5, result.CodeChanges.FilesModifiedCount);

        Assert.True(result.ModelMetrics.ContainsKey("gpt-4o"));
        var model = result.ModelMetrics["gpt-4o"];
        Assert.Equal(10, model.Requests.Count);
        Assert.Equal(1.5, model.Requests.Cost);
        Assert.Equal(50000, model.Usage.InputTokens);
        Assert.Equal(5000, model.Usage.OutputTokens);
        Assert.Equal(20000, model.Usage.CacheReadTokens);
        Assert.Equal(10000, model.Usage.CacheWriteTokens);
        Assert.Equal(1000, model.Usage.ReasoningTokens);

        Assert.Equal("gpt-4o", result.CurrentModel);
        Assert.Equal(3000, result.LastCallInputTokens);
        Assert.Equal(500, result.LastCallOutputTokens);
    }

    [Fact]
    public void Deserialize_UsageGetMetricsResult_EmptyModelMetrics()
    {
        const string json = """
            {
              "totalPremiumRequestCost": 0,
              "totalUserRequests": 0,
              "totalApiDurationMs": 0,
              "sessionStartTime": 1713225600000,
              "lastCallInputTokens": 0,
              "lastCallOutputTokens": 0
            }
            """;

        var result = JsonSerializer.Deserialize<UsageGetMetricsResult>(json, Options);

        Assert.NotNull(result);
        Assert.Equal(0, result!.TotalPremiumRequestCost);
        Assert.Equal(0, result.TotalUserRequests);
        Assert.Equal(TimeSpan.Zero, result.TotalApiDurationMs);
        Assert.Empty(result.ModelMetrics);
        Assert.Null(result.CurrentModel);
    }
    #pragma warning restore CSDK001

    // ── MillisecondsTimeSpanConverter ────────────────────────────────────────

    [Fact]
    public void MillisecondsTimeSpanConverter_RoundTrip()
    {
        var converter = new MillisecondsTimeSpanConverter();
        var options = new JsonSerializerOptions();
        options.Converters.Add(converter);

        var original = TimeSpan.FromMilliseconds(12345.67);
        var json = JsonSerializer.Serialize(original, options);
        var deserialized = JsonSerializer.Deserialize<TimeSpan>(json, options);

        Assert.Equal(original, deserialized);
    }
}
