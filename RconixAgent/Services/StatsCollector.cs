using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Plugin.Host;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol.Models;
using RconixAgent.Utils;

namespace RconixAgent.Services;

/// <summary>
/// Collects comprehensive game server, player, plugin, and system stats.
/// </summary>
public sealed class StatsCollector
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly string _gameDirectory;
    private readonly TickTimeTracker _tickTimeTracker;
    private readonly NetworkCollector _networkCollector;
    private readonly IRconPassword _rconPassword;
    private readonly Action<Action> _nextWorldUpdate;
    private bool? _isHibernating;
    // Completed once game globals (map, max players, players, convars) are initialized by the first map load
    private readonly TaskCompletionSource _mapLoaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<int, long> _playerConnectTimes = new();

    public StatsCollector(BasePlugin plugin, AgentConfig config, string gameDirectory)
        : this(plugin, config, gameDirectory, new TickTimeTracker(), new NetworkCollector(),
            isMapLoaded: !string.IsNullOrEmpty(GetCurrentMap()))
    {
        _tickTimeTracker.Register(plugin);
        plugin.RegisterListener<Listeners.OnServerHibernationUpdate>(OnHibernationUpdate);
        plugin.RegisterListener<Listeners.OnMapStart>(OnMapStart);
    }

    internal StatsCollector(BasePlugin plugin, AgentConfig config, string gameDirectory,
        TickTimeTracker tickTimeTracker, NetworkCollector networkCollector, Action<Action>? nextWorldUpdate = null,
        bool isMapLoaded = true, IRconPassword? rconPassword = null)
    {
        if (isMapLoaded)
        {
            _mapLoaded.SetResult();
        }

        _plugin = plugin;
        _config = config;
        _gameDirectory = gameDirectory;
        _tickTimeTracker = tickTimeTracker;
        _networkCollector = networkCollector;
        _rconPassword = rconPassword ?? ConVarRconPassword.Instance;
        _nextWorldUpdate = nextWorldUpdate ?? Server.NextWorldUpdate;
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
    /// then game-state reads are dispatched to the next world update, including during hibernation.
    /// </summary>
    public async Task<ConnectPayload> GetConnectPayload(CancellationToken cancellationToken = default)
    {
        await _mapLoaded.Task.WaitAsync(cancellationToken).ConfigureAwait(false);

        ConnectPayload payload = await OnGameThread(() => new ConnectPayload
        {
            AuthToken = _config.AuthToken,
            AgentVersion = _plugin.ModuleVersion,
            CounterStrikeSharpVersion = GetCounterStrikeSharpVersion(),
            MetamodVersion = GetMetamodVersion(),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            Hostname = GetHostname(),
            ServerIp = GetServerIp(),
            Port = GetServerPort(),
            RconManagementEnabled = _config.RconServerManagementEnabled,
            RconPassword = ReadRconPassword(),
            Round = RoundUtils.GetCurrentRound(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        }, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        payload.CounterStrikeVersion = GetCounterStrikeVersion();
        payload.CpuUsage = SystemMetrics.GetCpuUsage();
        payload.MemoryInfo = SystemMetrics.GetMemoryInfo();
        return payload;
    }

    private Task<T> OnGameThread<T>(Func<T> collect, CancellationToken cancellationToken)
    {
        TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _nextWorldUpdate(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(cancellationToken);
                return;
            }

            try
            {
                completion.SetResult(collect());
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task.WaitAsync(cancellationToken);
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
        ReportPayload payload = await OnGameThread(() => new ReportPayload
        {
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            TickStats = _tickTimeTracker.GetAndReset(),
            Round = RoundUtils.GetCurrentRound(),
            IsHibernating = _isHibernating,
            RconPassword = ReadRconPassword(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        }, cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        payload.CpuUsage = SystemMetrics.GetCpuUsage();
        payload.MemoryInfo = SystemMetrics.GetMemoryInfo();
        payload.Network = _networkCollector.Collect();
        return payload;
    }

    /// <summary>
    /// Returns rcon_password while the panel manages RCON, otherwise null so that the password is not sent.
    /// </summary>
    private string? ReadRconPassword()
    {
        if (!_config.RconServerManagementEnabled)
        {
            return null;
        }

        try
        {
            return _rconPassword.Read();
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning(ex, "Failed to read rcon_password");
            return null;
        }
    }

    // Called on the game thread by the engine; do not infer hibernation from player count.
    internal void OnHibernationUpdate(bool isHibernating) => _isHibernating = isHibernating;

    internal void OnMapStart(string mapName) => _mapLoaded.TrySetResult();

    /// <summary>
    /// Primes the network baseline on a background worker before the first report.
    /// Must be serialized with GetReportPayload.
    /// </summary>
    public void ResetSystemCollection()
    {
        _networkCollector.Reset();
        _networkCollector.Collect();
    }

    public static string? GetCurrentMap()
    {
        try
        {
            return Server.MapName;
        }
        catch
        {
            return null;
        }
    }

    public static int GetMaxPlayers()
    {
        try
        {
            return Server.MaxPlayers;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Retrieves the Counter-Strike 2 version from game/csgo/steam.inf.
    /// </summary>
    public string? GetCounterStrikeVersion()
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
            _plugin?.Logger?.LogWarning(ex, "Failed to read steam.inf");
        }

        return null;
    }

    /// <summary>
    /// Retrieves the Metamod:Source version via convar or by inspecting binary files.
    /// </summary>
    public string? GetMetamodVersion()
    {
        try
        {
            string? mmCv = ConVar.Find("metamod_version")?.StringValue;
            if (!string.IsNullOrWhiteSpace(mmCv))
            {
                return mmCv.Trim();
            }
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning(ex, "Failed to read metamod_version convar");
        }

        return null;
    }

    public static string GetCounterStrikeSharpVersion() => Api.GetVersionString();

    /// <summary>
    /// Retrieves the server name from the hostname convar. Returns null if it cannot be determined.
    /// </summary>
    public static string? GetHostname()
    {
        try
        {
            string? hostname = ConVar.Find("hostname")?.StringValue;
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
    public static string? GetServerIp()
    {
        try
        {
            string? netPublicAdr = ConVar.Find("net_public_adr")?.StringValue;
            if (!string.IsNullOrWhiteSpace(netPublicAdr) && !string.Equals(netPublicAdr, "0.0.0.0", StringComparison.Ordinal))
            {
                return netPublicAdr;
            }

            string? ip = ConVar.Find("ip")?.StringValue;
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
    public static int? GetServerPort()
    {
        try
        {
            ConVar? hostPort = ConVar.Find("hostport");
            if (hostPort != null)
            {
                int port = hostPort.GetPrimitiveValue<int>();
                if (port > 0)
                {
                    return port;
                }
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
    public IReadOnlyList<PlayerInfo> GetPlayersList()
    {
        List<PlayerInfo> players = new List<PlayerInfo>();

        try
        {
            foreach (CCSPlayerController controller in Utilities.GetPlayers())
            {
                if (controller == null || !controller.IsValid)
                {
                    continue;
                }

                _playerConnectTimes.TryGetValue(controller.Slot, out long connectedAt);

                int kills = 0;
                int assists = 0;
                int deaths = 0;
                try
                {
                    if (controller.ActionTrackingServices != null)
                    {
                        CSMatchStats_t matchStats = controller.ActionTrackingServices.MatchStats;
                        kills = matchStats.Kills;
                        assists = matchStats.Assists;
                        deaths = matchStats.Deaths;
                    }
                }
                catch
                {
                    // ActionTrackingServices may be unavailable in warmup or non-competitive modes
                }

                players.Add(new PlayerInfo
                {
                    Slot = controller.Slot,
                    Nickname = controller.PlayerName,
                    SteamId = PlayerUtils.ResolveSteamId(controller),
                    IsBot = controller.IsBot,
                    Ping = controller.Ping,
                    ConnectedAt = connectedAt,
                    Kills = kills,
                    Assists = assists,
                    Deaths = deaths,
                    Team = PlayerUtils.ResolvePlayerTeam(controller),
                    IpAddress = controller.IpAddress
                });
            }
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogError(ex, "Error while gathering player list");
        }

        return players;
    }

    /// <summary>
    /// Gets loaded CounterStrikeSharp plugins and their versions.
    /// </summary>
    public IReadOnlyList<PluginInfo> GetInstalledPlugins()
    {
        try
        {
            // CounterStrikeSharp doesn't expose its plugin manager publicly, so read it from the Application singleton.
            // The field is only read, never modified, so bypassing its accessibility is safe.
#pragma warning disable S3011
            IPluginManager pluginManager = typeof(Application)
                .GetField("_pluginManager", BindingFlags.NonPublic | BindingFlags.Instance)?
                .GetValue(Application.Instance) as IPluginManager
                ?? throw new InvalidOperationException("Plugin manager not found");
#pragma warning restore S3011

            return pluginManager.GetLoadedPlugins()
                .Where(context => context.Plugin != null)
                .Select(context => new PluginInfo
                {
                    Name = context.Plugin.ModuleName,
                    Version = context.Plugin.ModuleVersion,
                    Author = context.Plugin.ModuleAuthor,
                    Description = context.Plugin.ModuleDescription,
                    Path = context.FilePath
                })
                .ToList();
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning(ex, "Failed to query loaded plugins");
            return [];
        }
    }
}
