using System.ComponentModel;
using Cursor.SDK;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

// ──────────────────────────────────────────────────────────────────
// Cursor.SDK — Interactive Console Chat Example (with Custom Tools)
// ──────────────────────────────────────────────────────────────────
// Run with:
//   CURSOR_API_KEY=crsr_... dotnet run --project samples/Cursor.SDK.Example
//
// Custom tools are bridged to the Cursor CLI via an embedded MCP
// server. The SDK handles all the wiring automatically — just pass
// AIFunction instances in SessionConfig.Tools.
//
// Prerequisites:
//   dotnet tool install -g Cursor.SDK.McpBridge
//   (or set CURSOR_SDK_BRIDGE_PATH to the McpBridge DLL)
// ──────────────────────────────────────────────────────────────────

using var loggerFactory = LoggerFactory.Create(b =>
    b.AddConsole().SetMinimumLevel(LogLevel.Warning));

var logger = loggerFactory.CreateLogger("Example");

await using var client = new CursorClient(new CursorClientOptions
{
    Logger = logger,
    // CursorToken is read from CURSOR_API_KEY by default.
    // You can also set it explicitly:
    // CursorToken = "crsr_...",
});

await client.StartAsync();

// ── Define custom tools ───────────────────────────────────────────
// These C# functions are automatically exposed to the AI via MCP.
// The AI can call them mid-conversation just like built-in tools.

[Description("Get the current weather for a city")]
static string GetWeather([Description("City name")] string city)
    => $"The weather in {city} is 72°F and sunny.";

[Description("Get the current UTC time")]
static string GetCurrentTime()
    => $"The current UTC time is {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}";

var tools = new List<AIFunction>
{
    AIFunctionFactory.Create(GetWeather),
    AIFunctionFactory.Create(GetCurrentTime),
};

// ── Create session ────────────────────────────────────────────────
await using var session = await client.CreateSessionAsync(new SessionConfig
{
    Model = "composer-2", // cheap model good for testing
    Tools = tools,             // custom tools bridged via MCP
    OnPermissionRequest = PermissionHandler.ApproveAll,
});

// ── Subscribe to streaming events ────────────────────────────────
bool streaming = false;
using var _ = session.On(evt =>
{
    switch (evt)
    {
        case AssistantMessageDeltaEvent delta:
            if (!streaming)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.Write("\nAssistant: ");
                Console.ResetColor();
                streaming = true;
            }
            Console.Write(delta.Data.DeltaContent);
            break;

        case AssistantMessageEvent when streaming:
            // Full message already printed via delta events
            Console.WriteLine();
            streaming = false;
            break;

        case AssistantMessageEvent msg:
            // Non-streaming fallback
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.Write("\nAssistant: ");
            Console.ResetColor();
            Console.WriteLine(msg.Data.Content);
            break;

        case ToolExecutionStartEvent toolStart:
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine($"\n  [tool: {toolStart.Data.ToolName} ({toolStart.Data.ToolCallId[..Math.Min(8, toolStart.Data.ToolCallId.Length)]}...)]");
            Console.ResetColor();
            break;

        case ToolExecutionCompleteEvent toolDone:
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"  [tool done: {toolDone.Data.ToolName}]");
            Console.ResetColor();
            break;

        case SessionStartEvent start:
            Console.ForegroundColor = ConsoleColor.DarkGray;
            Console.WriteLine($"  [session {start.Data.SessionId[..Math.Min(8, start.Data.SessionId.Length)]}... model: {start.Data.SelectedModel}]");
            Console.ResetColor();
            break;

        case SessionErrorEvent err:
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\nError [{err.Data.ErrorType}]: {err.Data.Message}");
            Console.ResetColor();
            break;
    }
});

// ── Chat loop ─────────────────────────────────────────────────────
Console.ForegroundColor = ConsoleColor.Green;
Console.WriteLine("Cursor.SDK Interactive Chat");
Console.WriteLine("Commands: 'quit' to exit, 'history' to show message log");
Console.ResetColor();
Console.WriteLine();

while (true)
{
    Console.ForegroundColor = ConsoleColor.White;
    Console.Write("You: ");
    Console.ResetColor();

    var input = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(input)) continue;
    if (input.Equals("quit", StringComparison.OrdinalIgnoreCase)) break;

    if (input.Equals("history", StringComparison.OrdinalIgnoreCase))
    {
        var history = await session.GetMessagesAsync();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine($"\n── Session history ({history.Count} events) ──");
        foreach (var evt in history)
        {
            switch (evt)
            {
                case UserMessageEvent u:
                    Console.WriteLine($"  User: {u.Data.Content}");
                    break;
                case AssistantMessageEvent a when a.Data.Content is { } c:
                    var preview = c.Length > 80 ? c[..80] + "..." : c;
                    Console.WriteLine($"  Asst: {preview}");
                    break;
            }
        }
        Console.WriteLine("───────────────────────────────────");
        Console.ResetColor();
        continue;
    }

    streaming = false;
    try
    {
        await session.SendAndWaitAsync(new MessageOptions { Prompt = input }, timeout: TimeSpan.FromSeconds(120));
    }
    catch (TimeoutException)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("\nRequest timed out.");
        Console.ResetColor();
    }
    catch (CursorSessionException ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\nSession error [{ex.ErrorType}]: {ex.Message}");
        Console.ResetColor();
    }

    Console.WriteLine();
}

Console.WriteLine("Goodbye!");
