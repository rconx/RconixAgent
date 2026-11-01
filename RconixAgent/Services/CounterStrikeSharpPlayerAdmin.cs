using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;

namespace RconixAgent.Services;

public sealed class CounterStrikeSharpPlayerAdmin : IPlayerAdmin
{
    public bool HasAdminData(ulong steamId) => AdminManager.GetPlayerAdminData(new SteamID(steamId)) != null;

    public uint GetImmunity(ulong steamId) => AdminManager.GetPlayerImmunity(new SteamID(steamId));

    public bool HasPermission(ulong steamId, string flag) => AdminManager.PlayerHasPermissions(new SteamID(steamId), flag);

    public bool InGroup(ulong steamId, string group) => AdminManager.PlayerInGroup(new SteamID(steamId), group);

    public void AddPermissions(ulong steamId, string[] flags) => AdminManager.AddPlayerPermissions(new SteamID(steamId), flags);

    public void AddToGroups(ulong steamId, string[] groups) => AdminManager.AddPlayerToGroup(new SteamID(steamId), groups);

    public void SetImmunity(ulong steamId, uint immunity) => AdminManager.SetPlayerImmunity(new SteamID(steamId), immunity);

    public void RemovePermissions(ulong steamId, string[] flags) => AdminManager.RemovePlayerPermissions(new SteamID(steamId), flags);

    public void RemoveFromGroups(ulong steamId, string[] groups) =>
        AdminManager.RemovePlayerFromGroup(new SteamID(steamId), true, groups);

    public void RemoveAdminData(ulong steamId) => AdminManager.RemovePlayerAdminData(new SteamID(steamId));
}
