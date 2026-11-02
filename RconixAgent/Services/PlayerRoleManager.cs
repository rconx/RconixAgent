using Microsoft.Extensions.Logging;
using RconixAgent.Config;

namespace RconixAgent.Services;

/// <summary>
/// Grants project members the admin flags, groups and immunity configured for their role, and undoes only what it
/// granted, so permissions from the server's own admin configuration are kept. Must be used on the main game thread.
/// </summary>
public sealed class PlayerRoleManager
{
    private readonly AgentConfig _config;
    private readonly IPlayerAdmin _admin;
    private readonly ILogger _logger;
    private readonly Dictionary<ulong, GrantedRole> _granted = [];

    public PlayerRoleManager(AgentConfig config, IPlayerAdmin admin, ILogger logger)
    {
        _config = config;
        _admin = admin;
        _logger = logger;
    }

    public void Grant(ulong steamId, string? role)
    {
        Revoke(steamId);
        if (role == null)
        {
            return;
        }

        RolePermissions? permissions = _config.GetRolePermissions(role);
        if (permissions == null)
        {
            _logger.LogWarning("Cannot grant unknown role {Role} to player {SteamId} (you might want to add this role to your agent plugin configuration)", role, steamId);
            return;
        }

        bool hadAdminData = _admin.HasAdminData(steamId);
        uint previousImmunity = _admin.GetImmunity(steamId);
        string[] flags = permissions.Flags.Where(flag => !_admin.HasPermission(steamId, flag)).ToArray();
        string[] groups = permissions.Groups.Where(group => !_admin.InGroup(steamId, group)).ToArray();

        if (flags.Length > 0)
        {
            _admin.AddPermissions(steamId, flags);
        }
        if (groups.Length > 0)
        {
            _admin.AddToGroups(steamId, groups);
        }
        bool raisesImmunity = permissions.Immunity > previousImmunity;
        if (raisesImmunity)
        {
            _admin.SetImmunity(steamId, permissions.Immunity);
        }

        _granted[steamId] = new GrantedRole(hadAdminData, flags, groups, raisesImmunity ? previousImmunity : null);
        _logger.LogInformation("Granted role {Role} to player {SteamId}", role, steamId);
    }

    public void Revoke(ulong steamId)
    {
        if (!_granted.Remove(steamId, out GrantedRole? granted))
        {
            return;
        }

        if (!granted.HadAdminData)
        {
            _admin.RemoveAdminData(steamId);
        }
        else
        {
            if (granted.Flags.Length > 0)
            {
                _admin.RemovePermissions(steamId, granted.Flags);
            }
            if (granted.Groups.Length > 0)
            {
                _admin.RemoveFromGroups(steamId, granted.Groups);
            }
            if (granted.PreviousImmunity is uint immunity)
            {
                _admin.SetImmunity(steamId, immunity);
            }
        }
        _logger.LogInformation("Revoked the role of player {SteamId}", steamId);
    }

    public void RevokeAll()
    {
        foreach (ulong steamId in _granted.Keys.ToArray())
        {
            Revoke(steamId);
        }
    }

    private sealed record GrantedRole(bool HadAdminData, string[] Flags, string[] Groups, uint? PreviousImmunity);
}
