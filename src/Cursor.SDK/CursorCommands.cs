namespace Cursor.SDK;

/// <summary>
/// Access to slash commands discovered for a session (populated from the agent's
/// <c>available_commands_update</c> notifications). Available via <see cref="CursorSession.Commands"/>.
/// </summary>
public sealed class SlashCommandApi
{
    private readonly CursorSession _session;
    private volatile IReadOnlyList<CommandsChangedCommand> _commands = [];

    internal SlashCommandApi(CursorSession session) => _session = session;

    /// <summary>Names of the currently available slash commands (e.g. "/commit").</summary>
    public IReadOnlyList<string> Available => [.. _commands.Select(c => c.Name)];

    /// <summary>The currently available slash commands with descriptions.</summary>
    public IReadOnlyList<CommandsChangedCommand> Commands => _commands;

    internal void Update(IReadOnlyList<CommandsChangedCommand> commands) => _commands = commands;

    /// <summary>Executes a slash command and returns immediately with the message ID.</summary>
    /// <param name="command">Command name, with or without the leading slash (e.g. "/commit").</param>
    /// <param name="args">Optional arguments appended after the command.</param>
    public Task<string> ExecuteAsync(string command, string? args = null, CancellationToken cancellationToken = default)
        => _session.SendAsync(new MessageOptions { Prompt = BuildPrompt(command, args) }, cancellationToken);

    /// <summary>Executes a slash command and waits for the assistant to finish responding.</summary>
    public Task<AssistantMessageEvent?> ExecuteAndWaitAsync(
        string command,
        string? args = null,
        TimeSpan timeout = default,
        CancellationToken cancellationToken = default)
        => _session.SendAndWaitAsync(new MessageOptions { Prompt = BuildPrompt(command, args) }, timeout, cancellationToken);

    private static string BuildPrompt(string command, string? args)
    {
        ArgumentException.ThrowIfNullOrEmpty(command);
        var cmd = command.StartsWith('/') ? command : "/" + command;
        return string.IsNullOrEmpty(args) ? cmd : $"{cmd} {args}";
    }
}
