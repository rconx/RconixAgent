namespace RconixAgent.Game;

/// <summary>
/// A console or chat command, as issued by a player or the server console.
/// </summary>
/// <param name="Caller">The player who issued the command, or null for the server console (including RCON).</param>
/// <param name="ArgString">Everything after the command name, as typed.</param>
/// <param name="Reply">Answers the caller where they issued the command. Valid only while the command is being
/// handled, as the game frees the command afterwards.</param>
/// <param name="IsChat">Whether the command was typed in chat, such as !kick, rather than in a console.</param>
public sealed record GameCommand(GamePlayer? Caller, string ArgString, Action<string> Reply, bool IsChat = false);
