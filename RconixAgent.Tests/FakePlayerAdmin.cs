using RconixAgent.Services;

namespace RconixAgent.Tests;

internal sealed record AdminData(SortedSet<string> Flags, SortedSet<string> Groups, uint Immunity);

internal sealed class FakePlayerAdmin : IPlayerAdmin
{
    private readonly Dictionary<ulong, AdminData> _admins = [];

    public string[] Flags(ulong steamId) => [.. _admins[steamId].Flags];

    public string[] Groups(ulong steamId) => [.. _admins[steamId].Groups];

    public bool HasAdminData(ulong steamId) => _admins.ContainsKey(steamId);

    public uint GetImmunity(ulong steamId) => _admins.TryGetValue(steamId, out AdminData? admin) ? admin.Immunity : 0;

    public bool HasPermission(ulong steamId, string flag) => _admins.TryGetValue(steamId, out AdminData? admin) && admin.Flags.Contains(flag);

    public bool InGroup(ulong steamId, string group) => _admins.TryGetValue(steamId, out AdminData? admin) && admin.Groups.Contains(group);

    public void AddPermissions(ulong steamId, string[] flags) => Admin(steamId).Flags.UnionWith(flags);

    public void AddToGroups(ulong steamId, string[] groups) => Admin(steamId).Groups.UnionWith(groups);

    public void SetImmunity(ulong steamId, uint immunity) => _admins[steamId] = Admin(steamId) with { Immunity = immunity };

    public void RemovePermissions(ulong steamId, string[] flags) => Admin(steamId).Flags.ExceptWith(flags);

    public void RemoveFromGroups(ulong steamId, string[] groups) => Admin(steamId).Groups.ExceptWith(groups);

    public void RemoveAdminData(ulong steamId) => _admins.Remove(steamId);

    private AdminData Admin(ulong steamId)
    {
        if (!_admins.TryGetValue(steamId, out AdminData? admin))
        {
            admin = new AdminData(new SortedSet<string>(StringComparer.Ordinal), new SortedSet<string>(StringComparer.Ordinal), 0);
            _admins[steamId] = admin;
        }
        return admin;
    }
}
