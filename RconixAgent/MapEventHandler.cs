using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent;

/// <summary>
/// Handles map loads, reporting the new map to the WebSocket server as soon as it has loaded, so that the panel does
/// not wait for the next report. The first map load before the agent is registered is dropped, as the CONNECT message
/// carries the map. The events are raised on the main game thread, where the handler only queues the map for sending.
/// </summary>
public sealed class MapEventHandler
{
    private readonly IGameServer _game;
    private readonly AgentWebSocketClient _wsClient;

    public MapEventHandler(IGameServer game, AgentWebSocketClient wsClient)
    {
        _game = game;
        _wsClient = wsClient;
    }

    public void Register()
    {
        _game.MapStarted += OnMapStarted;
    }

    private void OnMapStarted(object? sender, MapStartedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.MapName))
        {
            _wsClient.Send(MessageType.MapChange, new MapChangePayload { Map = e.MapName });
        }
    }
}
