using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
    private readonly ConcurrentDictionary<int, long> _playerConnectTimes = new();

    public StatsCollector(BasePlugin plugin, AgentConfig config, string gameDirectory)
        : this(plugin, config, gameDirectory, new TickTimeTracker(), new NetworkCollector())
    {
        _tickTimeTracker.Register(plugin);
    }

    internal StatsCollector(BasePlugin plugin, AgentConfig config, string gameDirectory,
        TickTimeTracker tickTimeTracker, NetworkCollector networkCollector)
    {
        _plugin = plugin;
        _config = config;
        _gameDirectory = gameDirectory;
        _tickTimeTracker = tickTimeTracker;
        _networkCollector = networkCollector;
    }

    /// <summary>
    /// Records player connection time.
    /// </summary>
    public void RecordPlayerConnected(int slot)
    {
        _playerConnectTimes[slot] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// Removes player connection time tracking.
    /// </summary>
    public void RecordPlayerDisconnected(int slot)
    {
        _playerConnectTimes.TryRemove(slot, out _);
    }

    /// <summary>
    /// Gathers all data required for the initial CONNECTION message. Must be called on main game thread.
    /// </summary>
    public ConnectPayload GetConnectPayload()
    {
        return new ConnectPayload
        {
            AuthToken = _config.AuthToken,
            AgentVersion = _plugin.ModuleVersion,
            CounterStrikeVersion = GetCounterStrikeVersion(),
            CounterStrikeSharpVersion = GetCounterStrikeSharpVersion(),
            MetamodVersion = GetMetamodVersion(),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            Hostname = GetHostname(),
            ServerIp = GetServerIp(),
            Port = GetServerPort(),
            SendConsoleLogs = _config.SendConsoleLogs,
            AllowRemoteExec = _config.AllowRemoteExec,
            CpuUsage = SystemMetrics.GetCpuUsage(),
            MemoryInfo = SystemMetrics.GetMemoryInfo(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        };
    }

    /// <summary>
    /// Starts a fresh registered reporting session and samples the network baseline.
    /// Must be called on the main game thread before scheduling the first report.
    /// </summary>
    public void Reset()
    {
        _tickTimeTracker.StartCollection();
        _networkCollector.Reset();
        _networkCollector.Collect();
    }

    /// <summary>
    /// Stops the reporting session and discards its samples and network baseline.
    /// </summary>
    public void StopCollection()
    {
        _tickTimeTracker.StopCollection();
        _networkCollector.Reset();
    }

    /// <summary>
    /// Gathers data for periodic REPORT message. Must be called on main game thread.
    /// </summary>
    public ReportPayload GetReportPayload()
    {
        return new ReportPayload
        {
            CpuUsage = SystemMetrics.GetCpuUsage(),
            MemoryInfo = SystemMetrics.GetMemoryInfo(),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            TickStats = _tickTimeTracker.GetAndReset(),
            Network = _networkCollector.Collect(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        };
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
