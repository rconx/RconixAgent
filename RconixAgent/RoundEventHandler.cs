using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent;

/// <summary>
/// Handles round start game events, forwarding the round number and team scores to the WebSocket server.
/// The events are raised on the main game thread, where the handler only reads the round and queues it for sending.
/// </summary>
public sealed class RoundEventHandler
{
    private readonly IGameServer _game;
    private readonly AgentWebSocketClient _wsClient;

    public RoundEventHandler(IGameServer game, AgentWebSocketClient wsClient)
    {
        _game = game;
        _wsClient = wsClient;
    }

    public void Register()
    {
        _game.RoundStarted += OnRoundStart;
    }

    private void OnRoundStart(object? sender, EventArgs e)
    {
        RoundInfo? round = _game.GetCurrentRound();
        if (round != null)
        {
            _wsClient.Send(MessageType.RoundStart, round);
        }
    }
}
