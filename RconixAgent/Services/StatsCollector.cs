using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol.Models;
using RconixAgent.Utils;

namespace RconixAgent.Services;

/// <summary>
/// Collects comprehensive game server, player, plugin, and system stats.
/// </summary>
public sealed class StatsCollector
{
    private const string RconPasswordConVar = "rcon_password";

    private readonly IGameServer _game;
    private readonly AgentConfig _config;
    private readonly string _agentVersion;
    private readonly ILogger _logger;
    private readonly string _gameDirectory;
    private readonly TickTimeTracker _tickTimeTracker;
    private readonly NetworkCollector _networkCollector = new();
    private readonly WorkshopMapScanner _workshopMapScanner;
    private bool? _isHibernating;
    // Completed once game globals (map, max players, players, convars) are initialized by the first map load
    private readonly TaskCompletionSource _mapLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<int, long> _playerConnectTimes = new();
    // The failures that have been logged with their level; a repeat is logged at the debug level, as the reports would
    // otherwise log the same stack trace every interval
    private readonly ConcurrentDictionary<string, byte> _loggedFailures = new(StringComparer.Ordinal);

    /// <summary>
    /// Subscribes to the game events the stats are gathered from. Must be called on the main game thread.
    /// </summary>
    public StatsCollector(IGameServer game, AgentConfig config, string agentVersion, ILogger logger)
    {
        _game = game;
        _config = config;
        _agentVersion = agentVersion;
        _logger = logger;
        _gameDirectory = ResolveGameDirectory();
        _workshopMapScanner = new WorkshopMapScanner(_gameDirectory);
        _tickTimeTracker = new TickTimeTracker(game);

        // Called on the game thread by the engine; do not infer hibernation from player count.
        game.HibernationChanged += (_, e) => _isHibernating = e.IsHibernating;
        game.MapStarted += (_, _) => _mapLoaded.TrySetResult();

        // On a hot reload the first map has already been loaded
        if (!string.IsNullOrEmpty(GetCurrentMap()))
        {
            _mapLoaded.TrySetResult();
        }
    }

    /// <summary>
    /// Records player connection time.
    /// </summary>
    public void RecordPlayerConnected(int slot, long connectedAt)
    {
        _playerConnectTimes[slot] = connectedAt;
    }

    /// <summary>
    /// Removes player connection time tracking.
    /// </summary>
    public void RecordPlayerDisconnected(int slot)
    {
        _playerConnectTimes.TryRemove(slot, out _);
    }

    /// <summary>
    /// Returns a complete CONNECT payload. Call from a background thread; waits for the first map load,
    /// then only the game-state reads are dispatched to the next world update, including during hibernation.
    /// </summary>
    public async Task<ConnectPayload> GetConnectPayload(CancellationToken cancellationToken = default)
    {
        await _mapLoaded.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        List<Action> failures = [];
        ConnectPayload payload = await _game.RunOnGameThreadAsync(() => new ConnectPayload
        {
            AuthToken = _config.AuthToken,
            AgentVersion = _agentVersion,
            CounterStrikeSharpVersion = _game.CounterStrikeSharpVersion,
            MetamodVersion = GetMetamodVersion(failures),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            Hostname = GetHostname(),
            ServerIp = GetServerIp(),
            Port = GetServerPort(),
            RconManagementEnabled = _config.RconServerManagementEnabled,
            RconPassword = ReadRconPassword(failures),
            Round = _game.GetCurrentRound(),
            Players = GetPlayersList(failures),
            Plugins = GetInstalledPlugins(failures)
        }, cancellationToken).ConfigureAwait(false);

        LogFailures(failures);
        cancellationToken.ThrowIfCancellationRequested();
        payload.CounterStrikeVersion = GetCounterStrikeVersion();
        payload.WorkshopMaps = GetWorkshopMaps();
        payload.CpuUsage = SystemMetrics.GetCpuUsage();
        payload.MemoryInfo = SystemMetrics.GetMemoryInfo();
        return payload;
    }

    /// <summary>
    /// Logs the failures recorded while reading the game state, after the reads, so not on the game thread.
    /// </summary>
    private static void LogFailures(List<Action> failures)
    {
        foreach (Action log in failures)
        {
            log();
        }
    }

    /// <summary>
    /// Logs a failure at the given level the first time it happens, and at the debug level when it happens again.
    /// </summary>
    private void LogFailure(LogLevel level, Exception exception, string message)
    {
#pragma warning disable CA2254 // Every caller passes a constant message
        _logger.Log(_loggedFailures.TryAdd(message, 0) ? level : LogLevel.Debug, exception, message);
#pragma warning restore CA2254
    }

    /// <summary>
    /// Starts a fresh registered game-state reporting session.
    /// Must be called on the main game thread before scheduling the first report.
    /// </summary>
    public void Reset()
    {
        _tickTimeTracker.StartCollection();
    }

    /// <summary>
    /// Stops game-state collection and discards its samples.
    /// </summary>
    public void StopCollection()
    {
        _tickTimeTracker.StopCollection();
    }

    /// <summary>
    /// Returns a complete REPORT payload. Call from a background thread and serialize calls
    /// with ResetSystemCollection to preserve the network sampling window.
    /// </summary>
    public async Task<ReportPayload> GetReportPayload(CancellationToken cancellationToken = default)
    {
        List<Action> failures = [];
        ReportPayload payload = await _game.RunOnGameThreadAsync(() => new ReportPayload
        {
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            Hostname = GetHostname(),
            ServerIp = GetServerIp(),
            TickStats = _tickTimeTracker.GetAndReset(),
            Round = _game.GetCurrentRound(),
            IsHibernating = _isHibernating,
            RconPassword = ReadRconPassword(failures),
            Players = GetPlayersList(failures),
            Plugins = GetInstalledPlugins(failures)
        }, cancellationToken).ConfigureAwait(false);

        LogFailures(failures);
        cancellationToken.ThrowIfCancellationRequested();
        payload.CpuUsage = SystemMetrics.GetCpuUsage();
        payload.MemoryInfo = SystemMetrics.GetMemoryInfo();
        payload.Network = _networkCollector.Collect();
        payload.WorkshopMaps = GetWorkshopMaps();
        return payload;
    }

    /// <summary>
    /// Primes the network baseline on a background worker before the first report.
    /// Must be serialized with GetReportPayload.
    /// </summary>
    public void ResetSystemCollection()
    {
        _networkCollector.Reset();
        _networkCollector.Collect();
    }

    /// <summary>
    /// Returns the game directory, falling back to the application base directory if it cannot be determined.
    /// </summary>
    private string ResolveGameDirectory()
    {
        try
        {
            string gameDirectory = _game.GameDirectory;
            if (!string.IsNullOrWhiteSpace(gameDirectory))
            {
                return gameDirectory;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to resolve game directory");
        }

        string fallbackDirectory = AppDomain.CurrentDomain.BaseDirectory;
        _logger.LogWarning("Game directory is unavailable, falling back to {Directory}", fallbackDirectory);
        return fallbackDirectory;
    }

    /// <summary>
    /// Returns rcon_password while the panel manages RCON, otherwise null so that the password is not sent.
    /// </summary>
    private string? ReadRconPassword(List<Action> failures)
    {
        if (!_config.RconServerManagementEnabled)
        {
            return null;
        }

        try
        {
            return _game.GetConVar(RconPasswordConVar) ?? string.Empty;
        }
        catch (Exception ex)
        {
            failures.Add(() => LogFailure(LogLevel.Warning, ex, "Failed to read rcon_password"));
            return null;
        }
    }

    private string? GetCurrentMap()
    {
        try
        {
            return _game.MapName;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Scans the downloaded workshop maps; reads the disk, so call off the main game thread.
    /// </summary>
    private IReadOnlyList<WorkshopMapInfo> GetWorkshopMaps()
    {
        try
        {
            return _workshopMapScanner.Scan();
        }
        catch (Exception ex)
        {
            LogFailure(LogLevel.Warning, ex, "Failed to scan the downloaded workshop maps");
            return [];
        }
    }

    private int GetMaxPlayers()
    {
        try
        {
            return _game.MaxPlayers;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Retrieves the Counter-Strike 2 version from game/csgo/steam.inf.
    /// </summary>
    private string? GetCounterStrikeVersion()
    {
        try
        {
            string? serverVersion = null;
            foreach (string line in File.ReadAllLines(Path.Combine(_gameDirectory, "csgo", "steam.inf")))
            {
                string[] parts = line.Split('=', 2);
                if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[1]))
                {
                    continue;
                }

                string key = parts[0].Trim();
                if (key.Equals("PatchVersion", StringComparison.OrdinalIgnoreCase))
                {
                    return parts[1].Trim();
                }
                else if (key.Equals("ServerVersion", StringComparison.OrdinalIgnoreCase))
                {
                    serverVersion = parts[1].Trim();
                }
            }

            if (serverVersion != null)
            {
                return serverVersion;
            }
        }
        catch (Exception ex)
        {
            LogFailure(LogLevel.Warning, ex, "Failed to read steam.inf");
        }

        return null;
    }

    /// <summary>
    /// Retrieves the Metamod:Source version from its convar.
    /// </summary>
    private string? GetMetamodVersion(List<Action> failures)
    {
        try
        {
            string? mmCv = _game.GetConVar("metamod_version");
            if (!string.IsNullOrWhiteSpace(mmCv))
            {
                return mmCv.Trim();
            }
        }
        catch (Exception ex)
        {
            failures.Add(() => LogFailure(LogLevel.Warning, ex, "Failed to read metamod_version convar"));
        }

        return null;
    }

    /// <summary>
    /// Retrieves the server name from the hostname convar. Returns null if it cannot be determined.
    /// </summary>
    private string? GetHostname()
    {
        try
        {
            string? hostname = _game.GetConVar("hostname");
            if (!string.IsNullOrWhiteSpace(hostname))
            {
                return hostname.Trim();
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    /// <summary>
    /// Resolves the server's IP address from game convars. Returns null if it cannot be determined.
    /// </summary>
    private string? GetServerIp()
    {
        try
        {
            string? netPublicAdr = _game.GetConVar("net_public_adr");
            if (!string.IsNullOrWhiteSpace(netPublicAdr) && !string.Equals(netPublicAdr, "0.0.0.0", StringComparison.Ordinal))
            {
                return netPublicAdr;
            }

            string? ip = _game.GetConVar("ip");
            if (!string.IsNullOrWhiteSpace(ip) && !string.Equals(ip, "0.0.0.0", StringComparison.Ordinal))
            {
                return ip;
            }
        }
        catch
        {
            // Ignore
        }
        return null;
    }

    /// <summary>
    /// Resolves the server's game port from the hostport convar. Returns null if it cannot be determined.
    /// </summary>
    private int? GetServerPort()
    {
        try
        {
            int? port = _game.GetIntConVar("hostport");
            if (port > 0)
            {
                return port;
            }
        }
        catch
        {
            // Ignore
        }

        return null;
    }

    /// <summary>
    /// Gets active player list including ping, connection time, nickname, steam ID, kills, assists, deaths, team CT/T.
    /// </summary>
    private List<PlayerInfo> GetPlayersList(List<Action> failures)
    {
        try
        {
            return _game.GetPlayers()
                .Select(player =>
                {
                    _playerConnectTimes.TryGetValue(player.Slot, out long connectedAt);
                    return new PlayerInfo
                    {
                        Slot = player.Slot,
                        Nickname = player.Name,
                        SteamId = PlayerUtils.ResolveSteamId(player),
                        IsBot = player.IsBot,
                        Ping = player.Ping,
                        ConnectedAt = connectedAt,
                        Kills = player.Kills,
                        Assists = player.Assists,
                        Deaths = player.Deaths,
                        Team = PlayerUtils.ResolvePlayerTeam(player),
                        IpAddress = player.IpAddress
                    };
                })
                .ToList();
        }
        catch (Exception ex)
        {
            failures.Add(() => LogFailure(LogLevel.Error, ex, "Error while gathering player list"));
            return [];
        }
    }

    /// <summary>
    /// Gets loaded CounterStrikeSharp plugins and their versions.
    /// </summary>
    private IReadOnlyList<PluginInfo> GetInstalledPlugins(List<Action> failures)
    {
        try
        {
            return _game.GetLoadedPlugins();
        }
        catch (Exception ex)
        {
            failures.Add(() => LogFailure(LogLevel.Warning, ex, "Failed to query loaded plugins"));
            return [];
        }
    }
}
