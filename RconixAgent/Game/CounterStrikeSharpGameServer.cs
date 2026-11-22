using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Plugin.Host;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Events;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.ValveConstants.Protobuf;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Game;

/// <summary>
/// The game server through CounterStrikeSharp. Kept free of agent logic, as it can only run on a game server.
/// </summary>
public sealed class CounterStrikeSharpGameServer : IGameServer
{
    public event EventHandler<TickEventArgs>? Tick;
    public event EventHandler<TickEventArgs>? EntityThinkStarted;
    public event EventHandler<TickEventArgs>? EntityThinkEnded;
    public event EventHandler<HibernationChangedEventArgs>? HibernationChanged;
    public event EventHandler<MapStartedEventArgs>? MapStarted;
    public event EventHandler<PlayerConnectedEventArgs>? PlayerConnected;
    public event EventHandler<PlayerAuthorizedEventArgs>? PlayerAuthorized;
    public event EventHandler<PlayerDisconnectedEventArgs>? PlayerDisconnected;
    public event EventHandler<PlayerChatEventArgs>? PlayerChatted;
    public event EventHandler? RoundStarted;
    public event EventHandler<ServerShuttingDownEventArgs>? ShuttingDown;
    public event EventHandler? FatalShutdownStarted;

    private readonly BasePlugin _plugin;

    /// <summary>
    /// Subscribes to the game events of the plugin. Must be called on the main game thread.
    /// </summary>
    public CounterStrikeSharpGameServer(BasePlugin plugin)
    {
        _plugin = plugin;
        plugin.RegisterListener<Listeners.OnTick>(() => Tick?.Invoke(this, new TickEventArgs(Stopwatch.GetTimestamp())));
        plugin.RegisterListener<Listeners.OnServerPreEntityThink>(() => EntityThinkStarted?.Invoke(this, new TickEventArgs(Stopwatch.GetTimestamp())));
        plugin.RegisterListener<Listeners.OnServerPostEntityThink>(() => EntityThinkEnded?.Invoke(this, new TickEventArgs(Stopwatch.GetTimestamp())));
        plugin.RegisterListener<Listeners.OnServerHibernationUpdate>(isHibernating => HibernationChanged?.Invoke(this, new HibernationChangedEventArgs(isHibernating)));
        plugin.RegisterListener<Listeners.OnMapStart>(mapName => MapStarted?.Invoke(this, new MapStartedEventArgs(mapName)));
        plugin.RegisterListener<Listeners.OnServerPreFatalShutdown>(() => FatalShutdownStarted?.Invoke(this, EventArgs.Empty));
        plugin.RegisterListener<Listeners.OnClientAuthorized>((slot, steamId) => PlayerAuthorized?.Invoke(this, new PlayerAuthorizedEventArgs(slot, steamId.SteamId64)));

        plugin.RegisterEventHandler<EventPlayerConnectFull>((@event, _) =>
        {
            GamePlayer? player = ToGamePlayer(@event.Userid);
            if (player != null)
            {
                PlayerConnected?.Invoke(this, new PlayerConnectedEventArgs(player));
            }
            return HookResult.Continue;
        });
        plugin.RegisterEventHandler<EventPlayerDisconnect>((@event, _) =>
        {
            PlayerDisconnected?.Invoke(this,
                new PlayerDisconnectedEventArgs(ToGamePlayer(@event.Userid), @event.Get<int>("userid"), @event.Reason));
            return HookResult.Continue;
        });
        plugin.RegisterEventHandler<EventPlayerChat>((@event, _) =>
        {
            PlayerChatted?.Invoke(this,
                new PlayerChatEventArgs(ToGamePlayer(Utilities.GetPlayerFromUserid(@event.Userid)), @event.Text, @event.Teamonly));
            return HookResult.Continue;
        });
        plugin.RegisterEventHandler<EventRoundStart>((_, _) =>
        {
            RoundStarted?.Invoke(this, EventArgs.Empty);
            return HookResult.Continue;
        });
        plugin.RegisterEventHandler<EventServerPreShutdown>((@event, _) =>
        {
            ShuttingDown?.Invoke(this, new ServerShuttingDownEventArgs(@event.Reason));
            return HookResult.Continue;
        });
    }

    public string CounterStrikeSharpVersion => Api.GetVersionString();

    public string GameDirectory => Server.GameDirectory;

    public string? MapName => Server.MapName;

    public int MaxPlayers => Server.MaxPlayers;

    public void RunOnGameThread(Action action) => Server.NextWorldUpdate(action);

    public string? GetConVar(string name) => ConVar.Find(name)?.StringValue;

    public int? GetIntConVar(string name) => ConVar.Find(name)?.GetPrimitiveValue<int>();

    public void SetConVar(string name, string value)
    {
        ConVar conVar = ConVar.Find(name) ?? throw new InvalidOperationException($"The {name} convar does not exist");
        conVar.StringValue = value;
    }

    public IReadOnlyList<GamePlayer> GetPlayers() =>
        Utilities.GetPlayers().Select(ToGamePlayer).OfType<GamePlayer>().ToList();

    public GamePlayer? FindPlayer(ulong steamId) => ToGamePlayer(Utilities.GetPlayerFromSteamId64(steamId));

    public void KickPlayer(int slot, NetworkDisconnectionReason reason) => Utilities.GetPlayerFromSlot(slot)?.Disconnect(reason);

    public void RegisterCommand(string name, string description, Action<GameCommand> handler) =>
        _plugin.AddCommand(name, description, (controller, info) =>
        {
            bool isChat = info.CallingContext == CommandCallingContext.Chat;
            handler(new GameCommand(ToGamePlayer(controller), info.ArgString,
                message => info.ReplyToCommand(isChat ? message : WithoutColors(message)), isChat));
        });

    public void RegisterChatListener(Func<int, string, bool> listener)
    {
        HookResult OnSay(CCSPlayerController? controller, CommandInfo info) =>
            controller != null && controller.IsValid && info.ArgCount > 1 && listener(controller.Slot, info.GetArg(1))
                ? HookResult.Handled
                : HookResult.Continue;

        _plugin.AddCommandListener("say", OnSay, HookMode.Pre);
        _plugin.AddCommandListener("say_team", OnSay, HookMode.Pre);
    }

    public bool HasPermission(ulong steamId, string flag) => AdminManager.PlayerHasPermissions(new SteamID(steamId), flag);

    public bool CanTarget(ulong callerSteamId, ulong targetSteamId) =>
        AdminManager.CanPlayerTarget(new SteamID(callerSteamId), new SteamID(targetSteamId));

    public void PrintToChat(int slot, string message) => Utilities.GetPlayerFromSlot(slot)?.PrintToChat(message);

    // An invalid or missing player, as for the server console, gets the server language
    public CultureInfo GetLanguage(int? slot) => PlayerOrNull(slot).GetLanguage();

    public void SetLanguage(ulong steamId, CultureInfo language) =>
        PlayerLanguageManager.Instance.SetLanguage(new SteamID(steamId), language);

    private static CCSPlayerController? PlayerOrNull(int? slot) =>
        slot is int value ? Utilities.GetPlayerFromSlot(value) : null;

    public PlayerButtons GetButtons(int slot)
    {
        // Pawn is the pawn the player controls, which is the observer pawn while dead or spectating; PlayerPawn would
        // be their own, which receives no keys then
        CBasePlayerPawn? pawn = Utilities.GetPlayerFromSlot(slot)?.Pawn.Value;
        return pawn is { IsValid: true, MovementServices: { } movement }
            ? (PlayerButtons)movement.Buttons.ButtonStates[0]
            : default;
    }

    public void PrintToCenterHtml(int slot, string html) => Utilities.GetPlayerFromSlot(slot)?.PrintToCenterHtml(html);

    public void SetMovementFrozen(int slot, bool frozen)
    {
        CCSPlayerPawn? pawn = Utilities.GetPlayerFromSlot(slot)?.PlayerPawn.Value;
        if (pawn == null || !pawn.IsValid || pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
        {
            return;
        }

        // Only a walking player is frozen, and only a player frozen this way is released, so that ladders, noclip
        // and other plugins' movement types are left alone
        (MoveType_t from, MoveType_t to) = frozen
            ? (MoveType_t.MOVETYPE_WALK, MoveType_t.MOVETYPE_OBSOLETE)
            : (MoveType_t.MOVETYPE_OBSOLETE, MoveType_t.MOVETYPE_WALK);
        if (pawn.MoveType != from)
        {
            return;
        }

        pawn.MoveType = to;
        pawn.ActualMoveType = to;
        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
    }

    public void PrintToServerConsole(string message) => Server.PrintToConsole(WithoutColors(message));

    /// <summary>
    /// Removes the chat colors, which are control characters, for a console, where they are not rendered.
    /// </summary>
    private static string WithoutColors(string message) => string.Concat(message.Where(c => !char.IsControl(c))).TrimStart();

    public void ExecuteCommand(string command) => Server.ExecuteCommand(command);

    public RoundInfo? GetCurrentRound()
    {
        try
        {
            CCSGameRules? gameRules = Utilities
                .FindAllEntitiesByDesignerName<CCSGameRulesProxy>("cs_gamerules")
                .FirstOrDefault()?
                .GameRules;
            if (gameRules == null)
            {
                return null;
            }

            int ctScore = 0;
            int tScore = 0;
            foreach (CCSTeam team in Utilities.FindAllEntitiesByDesignerName<CCSTeam>("cs_team_manager"))
            {
                if (team.TeamNum == (byte)CsTeam.CounterTerrorist)
                {
                    ctScore = team.Score;
                }
                else if (team.TeamNum == (byte)CsTeam.Terrorist)
                {
                    tScore = team.Score;
                }
            }

            return RoundInfo.FromRoundsPlayed(gameRules.TotalRoundsPlayed, ctScore, tScore);
        }
        catch
        {
            return null;
        }
    }

    public IReadOnlyList<PluginInfo> GetLoadedPlugins()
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

    private static GamePlayer? ToGamePlayer(CCSPlayerController? controller)
    {
        if (controller == null || !controller.IsValid)
        {
            return null;
        }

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

        return new GamePlayer
        {
            Slot = controller.Slot,
            Name = controller.PlayerName,
            SteamId = controller.SteamID,
            AuthorizedSteamId = controller.AuthorizedSteamID?.SteamId64,
            IsBot = controller.IsBot,
            IpAddress = controller.IpAddress,
            Ping = controller.Ping,
            Team = controller.Team,
            Kills = kills,
            Assists = assists,
            Deaths = deaths
        };
    }
}
