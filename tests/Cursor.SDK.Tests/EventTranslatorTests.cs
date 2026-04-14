using System.Text.Json;
using Cursor.SDK.Protocol;
using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests translation from raw StreamJsonMessages to public SessionEvents.
/// </summary>
public class EventTranslatorTests
{
    private const string TestSessionId = "test-session-123";

    // ── Assistant messages ────────────────────────────────────────────────────

    [Fact]
    public void Translate_AssistantMessage_WithContentBlocks_ReturnsAssistantMessageEvent()
    {
        var msg = new AssistantStreamMessage
        {
            Message = new AssistantStreamMessagePayload
            {
                Role = "assistant",
                Content =
                [
                    new AssistantContentBlock { Type = "text", Text = "Hello!" }
                ]
            }
            // No TimestampMs → final message
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var assistantEvt = Assert.IsType<AssistantMessageEvent>(evt);
        Assert.Equal("Hello!", assistantEvt.Data.Content);
    }

    [Fact]
    public void Translate_AssistantMessage_WithTimestampMs_ReturnsDeltaEvent()
    {
        var msg = new AssistantStreamMessage
        {
            TimestampMs = 1776206651678L,
            Message = new AssistantStreamMessagePayload
            {
                Content =
                [
                    new AssistantContentBlock { Type = "text", Text = "Streaming..." }
                ]
            }
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var deltaEvt = Assert.IsType<AssistantMessageDeltaEvent>(evt);
        Assert.Equal("Streaming...", deltaEvt.Data.DeltaContent);
    }

    [Fact]
    public void Translate_AssistantMessage_WithMultipleTextBlocks_ConcatenatesContent()
    {
        var msg = new AssistantStreamMessage
        {
            Message = new AssistantStreamMessagePayload
            {
                Content =
                [
                    new AssistantContentBlock { Type = "text", Text = "Hello, " },
                    new AssistantContentBlock { Type = "text", Text = "world!" }
                ]
            }
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var assistantEvt = Assert.IsType<AssistantMessageEvent>(evt);
        Assert.Equal("Hello, world!", assistantEvt.Data.Content);
    }

    [Fact]
    public void Translate_AssistantMessage_WithTopLevelContent_ReturnsAssistantMessageEvent()
    {
        var msg = new AssistantStreamMessage { Content = "Fallback content" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var assistantEvt = Assert.IsType<AssistantMessageEvent>(evt);
        Assert.Equal("Fallback content", assistantEvt.Data.Content);
    }

    [Fact]
    public void Translate_AssistantMessage_WithNoContent_ReturnsNull()
    {
        var msg = new AssistantStreamMessage();

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.Null(evt);
    }

    [Fact]
    public void Translate_AssistantMessage_SkipsNonTextBlocks()
    {
        var msg = new AssistantStreamMessage
        {
            Message = new AssistantStreamMessagePayload
            {
                Content =
                [
                    new AssistantContentBlock { Type = "tool_use" },       // skipped
                    new AssistantContentBlock { Type = "text", Text = "OK" }
                ]
            }
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var assistantEvt = Assert.IsType<AssistantMessageEvent>(evt);
        Assert.Equal("OK", assistantEvt.Data.Content);
    }

    // ── Tool call messages ────────────────────────────────────────────────────

    [Fact]
    public void Translate_ToolCallMessage_Started_ReturnsToolExecutionStartEvent()
    {
        using var doc = JsonDocument.Parse("""{"shellToolCall":{"command":"ls -la"}}""");
        var msg = new ToolCallStreamMessage
        {
            Subtype = "started",
            CallId = "tool_abc",
            ToolCall = doc.RootElement.Clone()
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var startEvt = Assert.IsType<ToolExecutionStartEvent>(evt);
        Assert.Equal("tool_abc", startEvt.Data.ToolCallId);
        Assert.Equal("shellToolCall", startEvt.Data.ToolName);
    }

    [Fact]
    public void Translate_ToolCallMessage_Completed_ReturnsToolExecutionCompleteEvent()
    {
        using var doc = JsonDocument.Parse("""{"editFileCall":{"path":"/tmp/x.txt","result":{}}}""");
        var msg = new ToolCallStreamMessage
        {
            Subtype = "completed",
            CallId = "tool_xyz",
            ToolCall = doc.RootElement.Clone()
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var completeEvt = Assert.IsType<ToolExecutionCompleteEvent>(evt);
        Assert.Equal("tool_xyz", completeEvt.Data.ToolCallId);
        Assert.Equal("editFileCall", completeEvt.Data.ToolName);
        Assert.False(completeEvt.Data.IsError);
    }

    [Fact]
    public void Translate_ToolCallMessage_UnknownSubtype_ReturnsNull()
    {
        var msg = new ToolCallStreamMessage { Subtype = "unknown", CallId = "x" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.Null(evt);
    }

    // ── Result messages ───────────────────────────────────────────────────────

    [Fact]
    public void Translate_ResultMessage_Success_ReturnsSessionIdleEvent()
    {
        var msg = new ResultStreamMessage { IsError = false, Result = "done" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.IsType<SessionIdleEvent>(evt);
    }

    [Fact]
    public void Translate_ResultMessage_Error_ReturnsSessionErrorEvent()
    {
        var msg = new ResultStreamMessage { IsError = true, Result = "Something failed" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var errEvt = Assert.IsType<SessionErrorEvent>(evt);
        Assert.Equal("Something failed", errEvt.Data.Message);
    }

    // ── Error messages ────────────────────────────────────────────────────────

    [Fact]
    public void Translate_ErrorMessage_ReturnsSessionErrorEvent()
    {
        var msg = new ErrorStreamMessage
        {
            Error = new ErrorPayload { Message = "CLI crashed" }
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var errEvt = Assert.IsType<SessionErrorEvent>(evt);
        Assert.Equal("CLI crashed", errEvt.Data.Message);
    }

    [Fact]
    public void Translate_ErrorMessage_NoPayload_UsesDefaultMessage()
    {
        var msg = new ErrorStreamMessage();

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var errEvt = Assert.IsType<SessionErrorEvent>(evt);
        Assert.Equal("Unknown CLI error", errEvt.Data.Message);
    }

    // ── System messages ───────────────────────────────────────────────────────

    [Fact]
    public void Translate_SystemMessage_Init_ReturnsSessionStartEvent()
    {
        var msg = new SystemStreamMessage
        {
            Subtype = "init",
            SessionId = "94719ccb-1234",
            Model = "Composer 2 Fast"
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var startEvt = Assert.IsType<SessionStartEvent>(evt);
        Assert.Equal("94719ccb-1234", startEvt.Data.SessionId);
        Assert.Equal("Composer 2 Fast", startEvt.Data.SelectedModel);
    }

    [Fact]
    public void Translate_SystemMessage_Init_FallsBackToSessionIdParam_WhenNoSessionIdInMessage()
    {
        var msg = new SystemStreamMessage { Subtype = "init" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var startEvt = Assert.IsType<SessionStartEvent>(evt);
        Assert.Equal(TestSessionId, startEvt.Data.SessionId);
    }

    [Fact]
    public void Translate_SystemMessage_WithMcpServers_ReturnsMcpLoadedEvent()
    {
        using var doc = JsonDocument.Parse("""{"server1": {}}""");
        var msg = new SystemStreamMessage
        {
            Subtype = "mcp_servers_loaded",
            McpServers = doc.RootElement.Clone()
        };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.IsType<SessionMcpServersLoadedEvent>(evt);
    }

    [Fact]
    public void Translate_SystemMessage_UnknownSubtype_ReturnsNull()
    {
        var msg = new SystemStreamMessage { Subtype = "other" };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.Null(evt);
    }

    [Fact]
    public void Translate_UserMessage_ReturnsNull()
    {
        var msg = new UserStreamMessage();

        var evt = EventTranslator.Translate(msg, TestSessionId);

        Assert.Null(evt);
    }

    // ── General ───────────────────────────────────────────────────────────────

    [Fact]
    public void Translate_AllEvents_HaveCurrentTimestamp()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);
        var msg = new ResultStreamMessage { IsError = false };

        var evt = EventTranslator.Translate(msg, TestSessionId);

        var after = DateTimeOffset.UtcNow.AddSeconds(1);
        Assert.NotNull(evt);
        Assert.InRange(evt.Timestamp, before, after);
    }
}
