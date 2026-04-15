using Cursor.SDK;
using Microsoft.Extensions.Logging;

// Run: dotnet run --project samples/Cursor.SDK.SmokeTest
// Optional: CURSOR_API_KEY=crsr_...  or rely on logged-in Cursor CLI user.
// Flags: --skip-send (only client + list models + create session), --model <id>

var argsList = args.ToList();
if (argsList.Contains("-h") || argsList.Contains("--help"))
{
    Console.WriteLine("""
        Cursor.SDK smoke test — exercises StartAsync, GetAuthStatusAsync, ListModelsAsync,
        CreateSessionAsync, ListSessionsAsync, and optionally SendAndWaitAsync.

        Usage:
          dotnet run --project samples/Cursor.SDK.SmokeTest [--skip-send] [--model <modelId>]

        Environment:
          CURSOR_API_KEY   API key (optional if using interactive CLI auth)
          CURSOR_AGENT_PATH  Path to cursor-agent binary (optional)
        """);
    return 0;
}

var skipSend = argsList.RemoveAll(a => a.Equals("--skip-send", StringComparison.OrdinalIgnoreCase)) > 0;
string? model = null;
var modelIdx = argsList.FindIndex(a => a.Equals("--model", StringComparison.OrdinalIgnoreCase));
if (modelIdx >= 0 && modelIdx + 1 < argsList.Count)
{
    model = argsList[modelIdx + 1];
    argsList.RemoveRange(modelIdx, 2);
}

if (argsList.Count > 0)
{
    Console.Error.WriteLine("Unknown arguments: " + string.Join(" ", argsList));
    return 2;
}

using var loggerFactory = LoggerFactory.Create(b =>
    b.AddConsole().SetMinimumLevel(LogLevel.Information));
var log = loggerFactory.CreateLogger("SmokeTest");

try
{
    await RunAsync(log, skipSend, model);
    return 0;
}
catch (Exception ex)
{
    log.LogError(ex, "Smoke test failed");
    return 1;
}

static async Task RunAsync(ILogger log, bool skipSend, string? model)
{
    log.LogInformation("=== CursorClient ===");
    await using var client = new CursorClient(new CursorClientOptions
    {
        Logger = log,
    });

    log.LogInformation("--- StartAsync ---");
    await client.StartAsync();

    log.LogInformation("--- GetAuthStatusAsync ---");
    var auth = await client.GetAuthStatusAsync();
    log.LogInformation("Authenticated: {Auth}, AuthType: {Type}",
        auth.IsAuthenticated, auth.AuthType ?? "(none)");

    log.LogInformation("--- ListModelsAsync ---");
    var models = await client.ListModelsAsync();
    foreach (var m in models)
    {
        var mult = m.Billing?.Multiplier is { } x ? $"{x}x" : "n/a";
        Console.WriteLine($"  {m.Id,-24} {m.Name,-22} billing: {mult}");
    }
    log.LogInformation("Listed {Count} model(s).", models.Count);

    log.LogInformation("--- CreateSessionAsync ---");
    await using var session = await client.CreateSessionAsync(new SessionConfig
    {
        Model = model,
        Streaming = true,
        OnPermissionRequest = PermissionHandler.ApproveAll,
    });
    log.LogInformation("SessionId: {Id}, configured model: {Model}",
        session.SessionId, model ?? "(CLI default)");

    using var _ = session.On(evt =>
    {
        switch (evt)
        {
            case AssistantMessageDeltaEvent d:
                Console.Write(d.Data.DeltaContent);
                break;
            case SessionErrorEvent err:
                Console.WriteLine();
                log.LogWarning("[session error] {Type}: {Msg}", err.Data.ErrorType, err.Data.Message);
                break;
        }
    });

    log.LogInformation("--- ListSessionsAsync ---");
    var listed = await client.ListSessionsAsync();
    log.LogInformation("Persisted session(s): {Count}", listed.Count);
    foreach (var meta in listed)
        log.LogInformation("  id={Id} name={Name} created={Created}", meta.SessionId, meta.Name ?? "(unnamed)", meta.CreatedAt);

    // Test resuming a persisted session and fetching its messages
    if (listed.Count > 0)
    {
        var target = listed.First();
        log.LogInformation("--- ResumeSessionAsync ({Id}) ---", target.SessionId);
        try
        {
            await using var resumed = await client.ResumeSessionAsync(target.SessionId, new ResumeSessionConfig
            {
                OnPermissionRequest = PermissionHandler.ApproveAll,
            });
            log.LogInformation("Resumed session {Id}", resumed.SessionId);

            log.LogInformation("--- GetMessagesAsync ---");
            var messages = await resumed.GetMessagesAsync();
            log.LogInformation("Messages in session: {Count}", messages.Count);
            foreach (var msg in messages.Take(10))
            {
                var preview = msg switch
                {
                    UserMessageEvent u => u.Data.Content.Length > 80
                        ? u.Data.Content[..80] + "..."
                        : u.Data.Content,
                    AssistantMessageEvent a => a.Data.Content.Length > 80
                        ? a.Data.Content[..80] + "..."
                        : a.Data.Content,
                    _ => "(no content)",
                };
                log.LogInformation("  [{Type}] {Preview}", msg.Type, preview);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Resume/GetMessages test failed (may not be supported by CLI)");
        }
    }

    if (skipSend)
    {
        log.LogInformation("--- SendAndWaitAsync skipped (--skip-send) ---");
        return;
    }

    log.LogInformation("--- SendAndWaitAsync (short prompt) ---");
    const string prompt = "Reply with a single word: pong";
    Console.WriteLine();
    Console.Write("Assistant: ");
    var reply = await session.SendAndWaitAsync(
        new MessageOptions { Prompt = prompt },
        timeout: TimeSpan.FromMinutes(2));
    Console.WriteLine();
    if (reply?.Data.Content is { } text)
        log.LogInformation("Final assistant message length: {Len} chars.", text.Length);

    log.LogInformation("=== Smoke test finished OK ===");
}
