using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using RconixAgent.Config;

namespace RconixAgent.Services;

/// <summary>
/// Grants project members the admin flags, groups and immunity configured for their role, and undoes only what it
/// granted, so permissions from the server's own admin configuration are kept. Changing roles must be done on the main
/// game thread, as it changes AdminManager's admin data; it does not log, so that callers can log off the game thread.
/// </summary>
public sealed class PlayerRoleManager
{
    private readonly AgentConfig _config;
    private readonly Dictionary<ulong, GrantedRole> _granted = [];

    public PlayerRoleManager(AgentConfig config)
    {
        _config = config;
    }

    /// <summary>
    /// Whether the role has permissions configured, so that it can be granted. May be called from any thread.
    /// </summary>
    public bool IsKnownRole(string role) => _config.GetRolePermissions(role) != null;

    /// <summary>
    /// Replaces the role granted to the player with the given known role.
    /// </summary>
    public void Grant(ulong steamId, string role)
    {
        RolePermissions permissions = _config.GetRolePermissions(role)
            ?? throw new ArgumentException($"Unknown role {role}", nameof(role));
        Revoke(steamId);

        SteamID player = new(steamId);
        bool hadAdminData = AdminManager.GetPlayerAdminData(player) != null;
        uint previousImmunity = AdminManager.GetPlayerImmunity(player);
        string[] flags = permissions.Flags.Where(flag => !AdminManager.PlayerHasPermissions(player, flag)).ToArray();
        string[] groups = permissions.Groups.Where(group => !AdminManager.PlayerInGroup(player, group)).ToArray();

        // Also creates the admin data when there is none, as AdminManager keeps immunity only in existing admin data
        AdminManager.AddPlayerPermissions(player, flags);
        if (groups.Length > 0)
        {
            AdminManager.AddPlayerToGroup(player, groups);
            // Works around a CounterStrikeSharp bug: AddPlayerToGroup records the membership only when it creates the
            // admin data, so a player who already has admin data would get the group's flags but not the group itself.
            // Harmless once the framework is fixed, as adding a group the player is already in changes nothing.
            AdminManager.GetPlayerAdminData(player)!.Groups.UnionWith(groups);
        }
        bool raisesImmunity = permissions.Immunity > previousImmunity;
        if (raisesImmunity)
        {
            AdminManager.SetPlayerImmunity(player, permissions.Immunity);
        }

        _granted[steamId] = new GrantedRole(hadAdminData, flags, groups, raisesImmunity ? previousImmunity : null);
    }

    /// <summary>
    /// Revokes the role granted to the player.
    /// </summary>
    /// <returns>True if the player had a granted role.</returns>
    public bool Revoke(ulong steamId)
    {
        if (!_granted.Remove(steamId, out GrantedRole? granted))
        {
            return false;
        }

        SteamID player = new(steamId);
        if (!granted.HadAdminData)
        {
            AdminManager.RemovePlayerAdminData(player);
        }
        else
        {
            if (granted.Flags.Length > 0)
            {
                AdminManager.RemovePlayerPermissions(player, granted.Flags);
            }
            if (granted.Groups.Length > 0)
            {
                AdminManager.RemovePlayerFromGroup(player, true, granted.Groups);
            }
            if (granted.PreviousImmunity is uint immunity)
            {
                AdminManager.SetPlayerImmunity(player, immunity);
            }
        }
        return true;
    }

    /// <summary>
    /// Revokes every granted role.
    /// </summary>
    /// <returns>The players whose roles were revoked.</returns>
    public IReadOnlyList<ulong> RevokeAll()
    {
        ulong[] steamIds = _granted.Keys.ToArray();
        foreach (ulong steamId in steamIds)
        {
            Revoke(steamId);
        }
        return steamIds;
    }

    private sealed record GrantedRole(bool HadAdminData, string[] Flags, string[] Groups, uint? PreviousImmunity);
}
