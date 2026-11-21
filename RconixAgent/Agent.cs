using Microsoft.Extensions.Logging;
using RconixAgent.Commands;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Handlers;
using RconixAgent.Menus;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent;

/// <summary>
/// The agent running on a game server: connects to the agent server, reports the game state and handles the
/// server's commands. Started and disposed on the main game thread, by the plugin's Load and Unload. Afterwards only
/// work that needs the game (player entities, admin data, convars, game state), and logging its outcome, runs on the
/// main game thread; parsing, validation, serialization and all WebSocket work run on background threads.
/// </summary>
public sealed class Agent : IDisposable
{
    private readonly IGameServer _game;
    private readonly AgentConfig _config;
    private readonly string _version;
    private readonly ILogger _logger;

    private AgentWebSocketClient? _wsClient;
    private PeriodicReportService? _periodicReportService;
    private PlayerRoleManager? _roleManager;
    private MenuManager? _menus;
    private int _disconnectReported;

    public Agent(IGameServer game, AgentConfig config, string version, ILogger logger)
    {
        _game = game;
        _config = config;
        _version = version;
        _logger = logger;
    }

    /// <summary>
    /// Starts the agent with a config that <see cref="AgentConfig.Validate"/> found valid.
    /// </summary>
    public void Start()
    {
        _logger.LogDebug("Initializing RconixAgent (v{Version})...", _version);

        // Initialize Services
        StatsCollector statsCollector = new StatsCollector(_game, _config, _version, _logger);

        // Initialize WebSocket Client; only the game-state reads of the CONNECT payload run on the main game thread, on the next world update (including during hibernation)
        _wsClient = new AgentWebSocketClient(_config, statsCollector.GetConnectPayload, _logger);
        _roleManager = new PlayerRoleManager(_config);
        // Bans the server reports are remembered, so banned players who join again are kicked without asking it
        BannedPlayersCache bannedPlayers = new BannedPlayersCache(_config.BannedPlayersCacheSize);
        PlayerCommandHandler playerCommandHandler = new PlayerCommandHandler(_game, _config, _roleManager, bannedPlayers, _logger);
        RconCommandHandler rconCommandHandler = new RconCommandHandler(_config, _game, _logger);
        MapCommandHandler mapCommandHandler = new MapCommandHandler(_game, _logger);
        MessageDispatcher messageDispatcher = new MessageDispatcher(playerCommandHandler, rconCommandHandler, mapCommandHandler, _logger);

        // Roles are only trusted while connected: they are revoked when the connection is lost and sent again on reconnect
        _wsClient.Disconnected += OnDisconnected;

        // Hook Player Connect, Disconnect & Chat Events; disconnecting players lose the role granted to them
        new PlayerEventHandler(_game, statsCollector, _wsClient, _roleManager, bannedPlayers, _logger).Register();

        // Register the admin kick and ban commands; the agent server approves each kick and ban before it is applied
        PlayerModerationService moderation = new PlayerModerationService(_game, _wsClient, bannedPlayers, _logger);
        new AdminCommands(_game, moderation).Register();

        // Register the admin menu, which kicks and bans through the same service
        _menus = new MenuManager(_game, _logger);
        _menus.Register();
        new AdminMenu(_game, moderation, _menus, _config, _logger).Register();

        // Hook Round Start Events
        new RoundEventHandler(_game, _wsClient).Register();

        // Report every map change as soon as the new map has loaded
        new MapEventHandler(_game, _wsClient).Register();

        // Tell the server why it is about to lose the connection when the game server shuts down or crashes
        _game.ShuttingDown += OnShuttingDown;
        _game.FatalShutdownStarted += OnFatalShutdownStarted;

        // Start Periodic Reporting if configured; subscribes to connection events, so it must precede the client start
        _periodicReportService = new PeriodicReportService(_config, statsCollector, _wsClient, _game, _logger);
        _periodicReportService.Start();

        // Start WebSocket Client Connection; the CONNECT message is held until the first map loads.
        // Server messages are dispatched on the receiving thread, once registered; the handlers post only their game
        // actions to the game thread, bound to the connection that requested them.
        _wsClient.Start(messageDispatcher.Dispatch);

        _logger.LogInformation("RconixAgent v{Version} successfully loaded. Target Server URL: {Url}", _version, _config.ServerUrl);
        if (_config.LogLevel != LogLevel.Information)
        {
            _logger.LogInformation("Log level: {Level}", _config.LogLevel.ToString());
        }
    }

    /// <summary>
    /// Tells the server why the agent is about to disconnect, once: the first reason reported is the one the server
    /// keeps. Waits briefly until the message is sent, as the process may exit right after.
    /// </summary>
    public void ReportDisconnect(string? reason)
    {
        AgentWebSocketClient? wsClient = _wsClient;
        if (wsClient == null || Interlocked.Exchange(ref _disconnectReported, 1) == 1)
        {
            return;
        }

        _logger.LogInformation("Disconnecting from the server: {Reason}", reason);
        wsClient.SendDisconnect(reason);
    }

    public void Dispose()
    {
        _logger.LogDebug("Unloading RconixAgent...");

        // Close the open menus, so that no admin is left frozen in place
        _menus?.Dispose();
        _menus = null;

        // Stop periodic reporting
        _periodicReportService?.Dispose();
        _periodicReportService = null;

        // Disconnect WebSocket; roles are revoked below, so the disconnect must not queue another revocation
        if (_wsClient != null)
        {
            _wsClient.Disconnected -= OnDisconnected;
        }
        _game.ShuttingDown -= OnShuttingDown;
        _game.FatalShutdownStarted -= OnFatalShutdownStarted;
        _wsClient?.Dispose();
        _wsClient = null;

        // Revoke granted roles, so a reloaded agent does not leave stale admin permissions behind
        int revoked = _roleManager?.RevokeAll().Count ?? 0;
        _roleManager = null;
        if (revoked > 0)
        {
            _logger.LogInformation("Revoked the roles of {Count} players", revoked);
        }

        _logger.LogInformation("RconixAgent unloaded.");
    }

    private void OnShuttingDown(object? sender, ServerShuttingDownEventArgs e) =>
        ReportDisconnect(e.Reason);

    private void OnFatalShutdownStarted(object? sender, EventArgs e) => ReportDisconnect(DisconnectReason.Crash);

    /// <summary>
    /// Revokes every granted role once the connection is lost, as the server cannot report roles revoked meanwhile;
    /// it sends the current roles of the players on the server when the agent connects again.
    /// </summary>
    private void OnDisconnected(object? sender, EventArgs e)
    {
        PlayerRoleManager? roleManager = _roleManager;
        if (roleManager != null)
        {
            _ = RevokeAllRolesAsync(roleManager);
        }
    }

    private async Task RevokeAllRolesAsync(PlayerRoleManager roleManager)
    {
        try
        {
            IReadOnlyList<ulong> revoked = await _game.RunOnGameThreadAsync(roleManager.RevokeAll).ConfigureAwait(false);
            foreach (ulong steamId in revoked)
            {
                _logger.LogInformation("Revoked the role of player {SteamId} as the connection was lost", steamId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to revoke the granted roles");
        }
    }
}
