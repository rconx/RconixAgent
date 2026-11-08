using Microsoft.Extensions.Logging;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles CHANGE_MAP, which the panel sends to change the map, either to a map by name or to a workshop item.
/// Called on the WebSocket receiving thread, where requests are parsed and validated; the map change is posted to the
/// main game thread, which also logs its outcome. A change still queued once the connection that requested it is
/// lost is dropped.
/// </summary>
public sealed class MapCommandHandler
{
    private const int MaxMapNameLength = 128;

    private readonly IGameServer _game;
    private readonly ILogger _logger;

    public MapCommandHandler(IGameServer game, ILogger logger)
    {
        _game = game;
        _logger = logger;
    }

    public void HandleChangeMap(IAgentConnection connection, AgentMessage message)
    {
        ChangeMapRequest? req = message.GetPayloadAsJsonSafe<ChangeMapRequest>();
        if (req == null)
        {
            _logger.LogWarning("Failed to parse CHANGE_MAP request: {Body}", message.GetPayloadAsString());
            return;
        }

        string? map = string.IsNullOrWhiteSpace(req.Map) ? null : req.Map;
        long? workshopId = req.WorkshopId;
        if (map == null && workshopId == null)
        {
            _logger.LogError("Cannot change the map: CHANGE_MAP request has neither a map nor a workshop ID: {Body}",
                message.GetPayloadAsString());
            return;
        }

        if (map != null)
        {
            if (workshopId != null)
            {
                _logger.LogWarning("CHANGE_MAP request has both map {Map} and workshop ID {WorkshopId}, changing to the map",
                    map, workshopId);
            }

            if (!IsValidMapName(map))
            {
                _logger.LogWarning("Cannot change the map to {Map}: the map name is invalid", map);
                return;
            }

            RunIfActive(connection, $"map {map}", $"changelevel {map}");
            return;
        }

        if (workshopId <= 0)
        {
            _logger.LogWarning("Cannot change the map to workshop item {WorkshopId}: the workshop ID is invalid", workshopId);
            return;
        }

        ulong id = (ulong)workshopId!.Value;
        RunIfActive(connection, $"workshop item {id}", $"host_workshop_map {id}");
    }

    private void RunIfActive(IAgentConnection connection, string target, string command)
    {
        _game.RunOnGameThread(() =>
        {
            if (!connection.IsActive)
            {
                _logger.LogWarning("Did not change the map to {Target}: the connection that requested it was lost", target);
                return;
            }

            try
            {
                _game.ExecuteCommand(command);
                _logger.LogInformation("Changing the map to {Target}", target);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to change the map to {Target}", target);
            }
        });
    }

    /// <summary>
    /// The map name goes into a console command, so it must not carry anything that would split or extend it.
    /// </summary>
    private static bool IsValidMapName(string map) =>
        map.Length <= MaxMapNameLength && map.All(IsAllowedCharacter);

    private static bool IsAllowedCharacter(char character) =>
        char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.' or '/';
}
