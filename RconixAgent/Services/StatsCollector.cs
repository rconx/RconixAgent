using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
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
using System.Text.RegularExpressions;
using RconixAgent.Config;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Services;

/// <summary>
/// Collects comprehensive game server, player, plugin, and system stats.
/// </summary>
public sealed class StatsCollector
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly ConcurrentDictionary<int, DateTime> _playerConnectTimes = new();

    public StatsCollector(BasePlugin plugin, AgentConfig config)
    {
        _plugin = plugin;
        _config = config;
    }

    /// <summary>
    /// Records player connection time.
    /// </summary>
    public void RecordPlayerConnected(int slot)
    {
        _playerConnectTimes[slot] = DateTime.UtcNow;
    }

    /// <summary>
    /// Removes player connection time tracking.
    /// </summary>
    public void RecordPlayerDisconnected(int slot)
    {
        _playerConnectTimes.TryRemove(slot, out _);
    }

    /// <summary>
    /// Safely gathers all data required for the initial CONNECTION message on the main game thread.
    /// </summary>
    public Task<ConnectPayload> GetConnectPayloadAsync()
    {
        return ThreadDispatcher.RunOnMainThreadAsync(GetConnectPayload);
    }

    /// <summary>
    /// Safely gathers data for periodic REPORT message on the main game thread.
    /// </summary>
    public Task<ReportPayload> GetReportPayloadAsync()
    {
        return ThreadDispatcher.RunOnMainThreadAsync(GetReportPayload);
    }

    /// <summary>
    /// Gathers all data required for the initial CONNECTION message. Must be called on main game thread.
    /// </summary>
    public ConnectPayload GetConnectPayload()
    {
        return new ConnectPayload
        {
            AuthToken = _config.AuthToken,
            AgentVersion = _config.AgentVersion,
            CounterStrikeVersion = GetCounterStrikeVersion(),
            CounterStrikeSharpVersion = GetCounterStrikeSharpVersion(),
            MetamodVersion = GetMetamodVersion(),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            ServerIp = GetServerIp(),
            Port = GetServerPort(),
            CpuUsage = SystemMetrics.GetCpuUsage(),
            MemoryUsage = SystemMetrics.GetMemoryUsage(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        };
    }

    /// <summary>
    /// Gathers data for periodic REPORT message. Must be called on main game thread.
    /// </summary>
    public ReportPayload GetReportPayload()
    {
        return new ReportPayload
        {
            CpuUsage = SystemMetrics.GetCpuUsage(),
            MemoryUsage = SystemMetrics.GetMemoryUsage(),
            MaxPlayersLimit = GetMaxPlayers(),
            Map = GetCurrentMap(),
            Players = GetPlayersList(),
            Plugins = GetInstalledPlugins()
        };
    }

    public string GetCurrentMap()
    {
        try
        {
            return Server.MapName ?? "unknown";
        }
        catch
        {
            return "unknown";
        }
    }

    public int GetMaxPlayers()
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
    /// Retrieves the Counter-Strike 2 version by parsing steam.inf, with ConVar fallback.
    /// </summary>
    public string GetCounterStrikeVersion()
    {
        // 1. Try finding and parsing steam.inf
        try
        {
            var candidates = new List<string>();

            if (!string.IsNullOrWhiteSpace(ThreadDispatcher.GameDirectory))
            {
                candidates.Add(Path.Combine(ThreadDispatcher.GameDirectory, "steam.inf"));
                candidates.Add(Path.Combine(ThreadDispatcher.GameDirectory, "csgo", "steam.inf"));
                candidates.Add(Path.Combine(ThreadDispatcher.GameDirectory, "game", "csgo", "steam.inf"));
            }

            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "steam.inf"));
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "csgo", "steam.inf"));
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "csgo", "steam.inf"));

            if (!string.IsNullOrWhiteSpace(_plugin?.ModuleDirectory))
            {
                var dir = new DirectoryInfo(_plugin.ModuleDirectory);
                while (dir != null)
                {
                    candidates.Add(Path.Combine(dir.FullName, "steam.inf"));
                    candidates.Add(Path.Combine(dir.FullName, "csgo", "steam.inf"));
                    candidates.Add(Path.Combine(dir.FullName, "game", "csgo", "steam.inf"));
                    dir = dir.Parent;
                }
            }

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    var lines = File.ReadAllLines(path);
                    string? patchVer = null;
                    string? serverVer = null;
                    string? clientVer = null;

                    foreach (var rawLine in lines)
                    {
                        var line = rawLine.Trim();
                        if (line.StartsWith("PatchVersion=", StringComparison.OrdinalIgnoreCase))
                        {
                            patchVer = line.Substring("PatchVersion=".Length).Trim();
                        }
                        else if (line.StartsWith("ServerVersion=", StringComparison.OrdinalIgnoreCase))
                        {
                            serverVer = line.Substring("ServerVersion=".Length).Trim();
                        }
                        else if (line.StartsWith("ClientVersion=", StringComparison.OrdinalIgnoreCase))
                        {
                            clientVer = line.Substring("ClientVersion=".Length).Trim();
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(patchVer)) return patchVer;
                    if (!string.IsNullOrWhiteSpace(serverVer)) return serverVer;
                    if (!string.IsNullOrWhiteSpace(clientVer)) return clientVer;
                }
            }
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning("steam.inf check error: {Message}", ex.Message);
        }

        // 2. ConVar fallbacks
        try
        {
            var patchVersion = ConVar.Find("patchversion")?.StringValue;
            if (!string.IsNullOrWhiteSpace(patchVersion))
            {
                return patchVersion;
            }

            var buildId = ConVar.Find("buildid")?.StringValue;
            if (!string.IsNullOrWhiteSpace(buildId))
            {
                return buildId;
            }
        }
        catch
        {
            // Fallback
        }

        return "unknown";
    }

    /// <summary>
    /// Retrieves the Metamod:Source version via convar or by inspecting binary files.
    /// </summary>
    public string GetMetamodVersion()
    {
        // 1. Try querying metamod_version ConVar
        try
        {
            var mmCv = ConVar.Find("metamod_version")?.StringValue;
            if (!string.IsNullOrWhiteSpace(mmCv))
            {
                return mmCv.Trim();
            }
        }
        catch
        {
            // Ignore
        }

        // 2. Try inspecting Metamod binary file in addons/metamod/bin
        try
        {
            var pluginsDir = GetPluginsDirectory();
            var addonsDir = Directory.GetParent(Path.GetDirectoryName(pluginsDir) ?? "")?.FullName;
            if (string.IsNullOrWhiteSpace(addonsDir) && !string.IsNullOrWhiteSpace(ThreadDispatcher.GameDirectory))
            {
                addonsDir = Path.Combine(ThreadDispatcher.GameDirectory, "csgo", "addons");
            }

            if (!string.IsNullOrWhiteSpace(addonsDir) && Directory.Exists(addonsDir))
            {
                var candidates = new[]
                {
                    Path.Combine(addonsDir, "metamod", "bin", "linuxsteamrt64", "metamod.2.cs2.so"),
                    Path.Combine(addonsDir, "metamod", "bin", "win64", "metamod.2.cs2.dll"),
                    Path.Combine(addonsDir, "metamod", "bin", "metamod.2.cs2.so"),
                    Path.Combine(addonsDir, "metamod", "bin", "metamod.2.cs2.dll")
                };

                foreach (var binPath in candidates)
                {
                    if (File.Exists(binPath))
                    {
                        try
                        {
                            var vi = FileVersionInfo.GetVersionInfo(binPath);
                            if (!string.IsNullOrWhiteSpace(vi.ProductVersion))
                            {
                                return vi.ProductVersion.Trim();
                            }
                            if (!string.IsNullOrWhiteSpace(vi.FileVersion))
                            {
                                return vi.FileVersion.Trim();
                            }
                        }
                        catch
                        {
                            // Ignore
                        }

                        // Scan for embedded version string in binary (e.g. 2.0.0-dev+1313)
                        try
                        {
                            using var fs = File.OpenRead(binPath);
                            var buffer = new byte[Math.Min(fs.Length, 1024 * 1024)];
                            int read = fs.Read(buffer, 0, buffer.Length);
                            string text = System.Text.Encoding.ASCII.GetString(buffer, 0, read);

                            var match = Regex.Match(text, @"2\.\d+\.\d+(?:-(?:dev|git)\+\d+)?");
                            if (match.Success)
                            {
                                return match.Value;
                            }
                        }
                        catch
                        {
                            // Ignore
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning("Metamod version check error: {Message}", ex.Message);
        }

        return "unknown";
    }

    public string GetCounterStrikeSharpVersion()
    {
        try
        {
            var assembly = typeof(BasePlugin).Assembly;
            var infoVersion = FileVersionInfo.GetVersionInfo(assembly.Location).ProductVersion;
            if (!string.IsNullOrWhiteSpace(infoVersion))
            {
                return infoVersion;
            }
            return assembly.GetName().Version?.ToString() ?? "unknown";
        }
        catch
        {
            return typeof(BasePlugin).Assembly.GetName().Version?.ToString() ?? "unknown";
        }
    }

    public string GetServerIp()
    {
        if (!string.IsNullOrWhiteSpace(_config.ServerIp))
        {
            return _config.ServerIp;
        }

        try
        {
            var netPublicAdr = ConVar.Find("net_public_adr")?.StringValue;
            if (!string.IsNullOrWhiteSpace(netPublicAdr) && netPublicAdr != "0.0.0.0")
            {
                return netPublicAdr;
            }

            var ipCv = ConVar.Find("ip")?.StringValue;
            if (!string.IsNullOrWhiteSpace(ipCv) && ipCv != "0.0.0.0")
            {
                return ipCv;
            }
        }
        catch
        {
            // Ignore
        }

        return "127.0.0.1";
    }

    public int GetServerPort()
    {
        if (_config.ServerPort > 0)
        {
            return _config.ServerPort;
        }

        try
        {
            var hostPort = ConVar.Find("hostport");
            if (hostPort != null)
            {
                int port = hostPort.GetPrimitiveValue<int>();
                if (port > 0) return port;
            }
        }
        catch
        {
            // Ignore
        }

        return 27015;
    }

    /// <summary>
    /// Gets active player list including ping, connection time, nickname, steam ID, kills, assists, deaths, team CT/T.
    /// </summary>
    public List<PlayerInfo> GetPlayersList()
    {
        var players = new List<PlayerInfo>();

        try
        {
            foreach (var controller in Utilities.GetPlayers())
            {
                if (controller == null || !controller.IsValid) continue;

                var steamId = controller.AuthorizedSteamID?.SteamId64.ToString() 
                              ?? (controller.SteamID != 0 ? controller.SteamID.ToString() : (controller.IsBot ? "BOT" : "UNKNOWN"));

                double connTime = 0.0;
                if (_playerConnectTimes.TryGetValue(controller.Slot, out var connectUtc))
                {
                    connTime = Math.Round((DateTime.UtcNow - connectUtc).TotalSeconds, 1);
                }

                string teamName = controller.Team switch
                {
                    CsTeam.CounterTerrorist => "CT",
                    CsTeam.Terrorist => "T",
                    CsTeam.Spectator => "SPECTATOR",
                    _ => "NONE"
                };

                int kills = 0;
                int assists = 0;
                int deaths = 0;

                try
                {
                    if (controller.ActionTrackingServices != null)
                    {
                        var matchStats = controller.ActionTrackingServices.MatchStats;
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
                    Nickname = controller.PlayerName ?? "Unknown",
                    SteamId = steamId,
                    Ping = (int)controller.Ping,
                    ConnectionTime = connTime,
                    Kills = kills,
                    Assists = assists,
                    Deaths = deaths,
                    Team = teamName,
                    IpAddress = controller.IpAddress ?? string.Empty,
                    IsBot = controller.IsBot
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
    /// Gets installed CounterStrikeSharp plugins and their versions.
    /// Uses both CSS PluginManager reflection and directory scan.
    /// </summary>
    public List<PluginInfo> GetInstalledPlugins()
    {
        var pluginsMap = new Dictionary<string, PluginInfo>(StringComparer.OrdinalIgnoreCase);

        // 1. Try resolving via PluginManager from PluginContext DI
        try
        {
            var selfControlProp = _plugin?.GetType().GetProperty("SelfControl", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            var selfControl = selfControlProp?.GetValue(_plugin);
            if (selfControl != null)
            {
                var field = selfControl.GetType().GetField("_applicationServiceProvider", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (field?.GetValue(selfControl) is IServiceProvider sp)
                {
                    if (sp.GetService(typeof(IPluginManager)) is IPluginManager pm)
                    {
                        foreach (var context in pm.GetLoadedPlugins())
                        {
                            if (context.Plugin != null)
                            {
                                pluginsMap[context.Plugin.ModuleName] = new PluginInfo
                                {
                                    Name = context.Plugin.ModuleName,
                                    Version = context.Plugin.ModuleVersion ?? "unknown",
                                    Author = context.Plugin.ModuleAuthor ?? string.Empty,
                                    Description = context.Plugin.ModuleDescription ?? string.Empty,
                                    Path = context.FilePath ?? string.Empty
                                };
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogDebug("PluginManager reflection query: {Message}", ex.Message);
        }

        // 2. Scan plugins directory for any installed/unloaded plugins
        try
        {
            var pluginsDir = GetPluginsDirectory();
            if (Directory.Exists(pluginsDir))
            {
                var dllFiles = Directory.GetFiles(pluginsDir, "*.dll", SearchOption.AllDirectories);
                foreach (var dllPath in dllFiles)
                {
                    var fileName = Path.GetFileNameWithoutExtension(dllPath);
                    if (pluginsMap.ContainsKey(fileName)) continue;

                    string version = "unknown";
                    try
                    {
                        var vi = FileVersionInfo.GetVersionInfo(dllPath);
                        if (!string.IsNullOrWhiteSpace(vi.FileVersion))
                        {
                            version = vi.FileVersion;
                        }
                        else if (!string.IsNullOrWhiteSpace(vi.ProductVersion))
                        {
                            version = vi.ProductVersion;
                        }
                    }
                    catch
                    {
                        // Ignore inspection failures
                    }

                    pluginsMap[fileName] = new PluginInfo
                    {
                        Name = fileName,
                        Version = version,
                        Path = dllPath
                    };
                }
            }
        }
        catch (Exception ex)
        {
            _plugin?.Logger?.LogWarning("Directory scan plugins query error: {Message}", ex.Message);
        }

        return pluginsMap.Values.OrderBy(p => p.Name).ToList();
    }

    /// <summary>
    /// Returns the plugins root directory (e.g. game/csgo/addons/counterstrikesharp/plugins).
    /// </summary>
    public string GetPluginsDirectory()
    {
        if (!string.IsNullOrWhiteSpace(_plugin?.ModuleDirectory))
        {
            var parent = Directory.GetParent(_plugin.ModuleDirectory);
            if (parent != null && Directory.Exists(parent.FullName))
            {
                return parent.FullName;
            }
        }

        string gameDir = !string.IsNullOrWhiteSpace(ThreadDispatcher.GameDirectory) 
            ? ThreadDispatcher.GameDirectory 
            : AppDomain.CurrentDomain.BaseDirectory;

        return Path.Combine(gameDir, "csgo", "addons", "counterstrikesharp", "plugins");
    }
}
