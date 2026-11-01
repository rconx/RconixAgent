namespace RconixAgent.Services;

/// <summary>
/// The admin data of players, as CounterStrikeSharp's AdminManager keeps it.
/// </summary>
public interface IPlayerAdmin
{
    bool HasAdminData(ulong steamId);
    uint GetImmunity(ulong steamId);
    bool HasPermission(ulong steamId, string flag);
    bool InGroup(ulong steamId, string group);
    void AddPermissions(ulong steamId, string[] flags);
    void AddToGroups(ulong steamId, string[] groups);
    void SetImmunity(ulong steamId, uint immunity);
    void RemovePermissions(ulong steamId, string[] flags);
    void RemoveFromGroups(ulong steamId, string[] groups);
    void RemoveAdminData(ulong steamId);
}
