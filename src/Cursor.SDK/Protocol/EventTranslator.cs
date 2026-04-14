using System.Text;
using System.Text.Json;

namespace Cursor.SDK.Protocol;

/// <summary>
/// Translates raw <see cref="StreamJsonMessage"/> objects emitted by the Cursor CLI
/// into public-facing <see cref="SessionEvent"/> objects.
/// </summary>
internal static class EventTranslator
{
    public static SessionEvent? Translate(StreamJsonMessage message, string sessionId)
    {
        var now = DateTimeOffset.UtcNow;

        return message switch
        {
            AssistantStreamMessage assistant => TranslateAssistant(assistant, now),
            ToolCallStreamMessage toolCall   => TranslateToolCall(toolCall, now),
            ResultStreamMessage result       => TranslateResult(result, now),
            ErrorStreamMessage error         => TranslateError(error, now),
            SystemStreamMessage system       => TranslateSystem(system, sessionId, now),
            UserStreamMessage                => null, // CLI echoes the prompt; ignore it
            _                               => null
        };
    }

    private static SessionEvent? TranslateAssistant(AssistantStreamMessage msg, DateTimeOffset now)
    {
        var content = ExtractTextContent(msg);
        if (content is null) return null;

        // Partial messages (emitted during generation) include timestamp_ms.
        // The final complete message does not.
        if (msg.TimestampMs.HasValue)
        {
            return new AssistantMessageDeltaEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new AssistantMessageDeltaData { DeltaContent = content }
            };
        }

        return new AssistantMessageEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = now,
            Data = new AssistantMessageData { Content = content }
        };
    }

    private static string? ExtractTextContent(AssistantStreamMessage msg)
    {
        // Try message.content[] blocks first
        if (msg.Message?.Content is { Count: > 0 } blocks)
        {
            var sb = new StringBuilder();
            foreach (var block in blocks)
            {
                if (block.Type == "text" && block.Text is not null)
                    sb.Append(block.Text);
            }
            return sb.Length > 0 ? sb.ToString() : null;
        }

        // Fallback to top-level content field
        return msg.Content;
    }

    private static SessionEvent? TranslateToolCall(ToolCallStreamMessage msg, DateTimeOffset now)
    {
        var callId = msg.CallId ?? string.Empty;
        var toolName = ExtractToolName(msg.ToolCall);

        return msg.Subtype switch
        {
            "started" => new ToolExecutionStartEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new ToolExecutionStartData
                {
                    ToolCallId = callId,
                    ToolName = toolName,
                    Arguments = msg.ToolCall
                }
            },
            "completed" => new ToolExecutionCompleteEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new ToolExecutionCompleteData
                {
                    ToolCallId = callId,
                    ToolName = toolName,
                    IsError = false
                }
            },
            _ => null
        };
    }

    /// <summary>
    /// Extracts the tool name from the tool_call payload.
    /// The payload is a JSON object with a single key identifying the tool type
    /// (e.g. "shellToolCall", "editFileCall", "readFileCall").
    /// </summary>
    private static string ExtractToolName(JsonElement? toolCall)
    {
        if (!toolCall.HasValue || toolCall.Value.ValueKind != JsonValueKind.Object)
            return "unknown";

        foreach (var prop in toolCall.Value.EnumerateObject())
            return prop.Name;

        return "unknown";
    }

    private static SessionEvent TranslateResult(ResultStreamMessage msg, DateTimeOffset now)
    {
        if (msg.IsError)
        {
            return new SessionErrorEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new SessionErrorData
                {
                    ErrorType = "error",
                    Message = msg.Result ?? "Unknown error"
                }
            };
        }

        return new SessionIdleEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = now,
            Data = new SessionIdleData()
        };
    }

    private static SessionEvent? TranslateError(ErrorStreamMessage msg, DateTimeOffset now)
    {
        return new SessionErrorEvent
        {
            Id = Guid.NewGuid(),
            Timestamp = now,
            Data = new SessionErrorData
            {
                ErrorType = "error",
                Message = msg.Error?.Message ?? "Unknown CLI error"
            }
        };
    }

    private static SessionEvent? TranslateSystem(SystemStreamMessage msg, string sessionId, DateTimeOffset now)
    {
        if (msg.Subtype == "init")
        {
            return new SessionStartEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new SessionStartData
                {
                    SessionId = msg.SessionId ?? sessionId,
                    SelectedModel = msg.Model
                }
            };
        }

        if (msg.McpServers.HasValue)
        {
            return new SessionMcpServersLoadedEvent
            {
                Id = Guid.NewGuid(),
                Timestamp = now,
                Data = new SessionMcpServersLoadedData()
            };
        }

        return null;
    }
}
