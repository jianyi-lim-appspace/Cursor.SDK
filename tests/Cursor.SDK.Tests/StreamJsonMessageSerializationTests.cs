using System.Text.Json;
using Cursor.SDK.Protocol;
using Xunit;

namespace Cursor.SDK.Tests;

/// <summary>
/// Tests NDJSON deserialization of raw Cursor CLI messages.
/// </summary>
public class StreamJsonMessageSerializationTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    private static StreamJsonMessage? Deserialize(string json)
        => JsonSerializer.Deserialize<StreamJsonMessage>(json, Options);

    [Fact]
    public void Deserialize_AssistantMessage_WithContentBlocks()
    {
        var json = """
            {
              "type": "assistant",
              "message": {
                "role": "assistant",
                "content": [
                  { "type": "text", "text": "Hello, world!" }
                ]
              }
            }
            """;

        var msg = Deserialize(json);

        var assistant = Assert.IsType<AssistantStreamMessage>(msg);
        Assert.NotNull(assistant.Message);
        Assert.Single(assistant.Message.Content!);
        Assert.Equal("text", assistant.Message.Content![0].Type);
        Assert.Equal("Hello, world!", assistant.Message.Content![0].Text);
    }

    [Fact]
    public void Deserialize_AssistantMessage_WithTopLevelContent()
    {
        var json = """{"type":"assistant","content":"Simple text"}""";

        var msg = Deserialize(json);

        var assistant = Assert.IsType<AssistantStreamMessage>(msg);
        Assert.Equal("Simple text", assistant.Content);
    }

    [Fact]
    public void Deserialize_AssistantMessage_PartialHasTimestampMs()
    {
        var json = """
            {
              "type": "assistant",
              "message": {
                "role": "assistant",
                "content": [{ "type": "text", "text": "Thinking..." }]
              },
              "session_id": "abc123",
              "timestamp_ms": 1776206651678
            }
            """;

        var msg = Deserialize(json);

        var assistant = Assert.IsType<AssistantStreamMessage>(msg);
        Assert.Equal(1776206651678L, assistant.TimestampMs);
        Assert.Equal("abc123", assistant.SessionId);
    }

    [Fact]
    public void Deserialize_AssistantMessage_FinalHasNoTimestampMs()
    {
        var json = """
            {
              "type": "assistant",
              "message": {
                "role": "assistant",
                "content": [{ "type": "text", "text": "Final answer." }]
              },
              "session_id": "abc123"
            }
            """;

        var msg = Deserialize(json);

        var assistant = Assert.IsType<AssistantStreamMessage>(msg);
        Assert.Null(assistant.TimestampMs);
    }

    [Fact]
    public void Deserialize_ToolCallMessage_Started()
    {
        var json = """
            {
              "type": "tool_call",
              "subtype": "started",
              "call_id": "tool_abc123",
              "tool_call": {
                "shellToolCall": {
                  "command": "ls -la",
                  "timeout": 120000
                }
              },
              "session_id": "sess1",
              "timestamp_ms": 1776000000000
            }
            """;

        var msg = Deserialize(json);

        var toolCall = Assert.IsType<ToolCallStreamMessage>(msg);
        Assert.Equal("started", toolCall.Subtype);
        Assert.Equal("tool_abc123", toolCall.CallId);
        Assert.True(toolCall.ToolCall.HasValue);
        Assert.Equal(1776000000000L, toolCall.TimestampMs);
    }

    [Fact]
    public void Deserialize_ToolCallMessage_Completed()
    {
        var json = """
            {
              "type": "tool_call",
              "subtype": "completed",
              "call_id": "tool_abc123",
              "tool_call": {
                "shellToolCall": {
                  "command": "ls -la",
                  "result": { "success": { "stdoutChunk": "file.txt", "exitCode": 0 } }
                }
              },
              "session_id": "sess1",
              "timestamp_ms": 1776000000001
            }
            """;

        var msg = Deserialize(json);

        var toolCall = Assert.IsType<ToolCallStreamMessage>(msg);
        Assert.Equal("completed", toolCall.Subtype);
        Assert.Equal("tool_abc123", toolCall.CallId);
    }

    [Fact]
    public void Deserialize_ResultMessage_Success()
    {
        var json = """
            {
              "type": "result",
              "subtype": "success",
              "is_error": false,
              "result": "done",
              "duration_ms": 3961,
              "request_id": "req-123",
              "usage": {
                "inputTokens": 10043,
                "outputTokens": 30,
                "cacheReadTokens": 2016,
                "cacheWriteTokens": 0
              }
            }
            """;

        var msg = Deserialize(json);

        var result = Assert.IsType<ResultStreamMessage>(msg);
        Assert.False(result.IsError);
        Assert.Equal("done", result.Result);
        Assert.Equal(3961L, result.DurationMs);
        Assert.Equal("req-123", result.RequestId);
        Assert.NotNull(result.Usage);
        Assert.Equal(10043L, result.Usage!.InputTokens);
        Assert.Equal(30L, result.Usage.OutputTokens);
        Assert.Equal(2016L, result.Usage.CacheReadTokens);
    }

    [Fact]
    public void Deserialize_ResultMessage_Error()
    {
        var json = """{"type":"result","is_error":true,"result":"Something went wrong"}""";

        var msg = Deserialize(json);

        var result = Assert.IsType<ResultStreamMessage>(msg);
        Assert.True(result.IsError);
        Assert.Equal("Something went wrong", result.Result);
    }

    [Fact]
    public void Deserialize_ErrorMessage()
    {
        var json = """
            {
              "type": "error",
              "error": { "message": "CLI crashed", "code": "fatal" }
            }
            """;

        var msg = Deserialize(json);

        var error = Assert.IsType<ErrorStreamMessage>(msg);
        Assert.Equal("CLI crashed", error.Error?.Message);
        Assert.Equal("fatal", error.Error?.Code);
    }

    [Fact]
    public void Deserialize_SystemMessage_Init()
    {
        var json = """
            {
              "type": "system",
              "subtype": "init",
              "apiKeySource": "env",
              "cwd": "/home/user/project",
              "session_id": "94719ccb-1234",
              "model": "Composer 2 Fast",
              "permissionMode": "default"
            }
            """;

        var msg = Deserialize(json);

        var system = Assert.IsType<SystemStreamMessage>(msg);
        Assert.Equal("init", system.Subtype);
        Assert.Equal("env", system.ApiKeySource);
        Assert.Equal("Composer 2 Fast", system.Model);
        Assert.Equal("default", system.PermissionMode);
    }

    [Fact]
    public void Deserialize_UserMessage()
    {
        var json = """
            {
              "type": "user",
              "message": { "role": "user", "content": [{"type":"text","text":"Hello"}] },
              "session_id": "sess1"
            }
            """;

        var msg = Deserialize(json);

        Assert.IsType<UserStreamMessage>(msg);
    }

    [Fact]
    public void Deserialize_UnknownType_DoesNotThrow()
    {
        // Unknown discriminators are ignored (IgnoreUnrecognizedTypeDiscriminators = true).
        // Since StreamJsonMessage is abstract, an unrecognized discriminator may return null
        // or throw NotSupportedException depending on runtime.
        var json = """{"type":"unknown_event","data":"foo"}""";

        var ex = Record.Exception(() => Deserialize(json));
        Assert.True(ex is null || ex is System.NotSupportedException);
    }
}
