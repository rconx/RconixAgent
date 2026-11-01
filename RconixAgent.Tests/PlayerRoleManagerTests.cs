using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Services;

namespace RconixAgent.Tests;

public sealed class PlayerRoleManagerTests
{
    private const ulong SteamId = 76561198000001001UL;
    private readonly FakePlayerAdmin _admin = new();
    private readonly PlayerRoleManager _manager;

    public PlayerRoleManagerTests()
    {
        AgentConfig config = new()
        {
            RolesOverride = new Dictionary<string, RolePermissions>(StringComparer.Ordinal)
            {
                ["MODERATOR"] = new RolePermissions { Flags = ["@css/kick"], Groups = ["#css/moderators"], Immunity = 50 },
                ["ADMIN"] = new RolePermissions { Flags = ["@css/kick", "@css/ban"], Immunity = 75 }
            }
        };
        _manager = new PlayerRoleManager(config, _admin, NullLogger.Instance);
    }

    [Fact]
    public void GrantGivesConfiguredFlagsGroupsAndImmunityAndANullRoleRemovesThem()
    {
        _manager.Grant(SteamId, "MODERATOR");
        Assert.Equal(["@css/kick"], _admin.Flags(SteamId));
        Assert.Equal(["#css/moderators"], _admin.Groups(SteamId));
        Assert.Equal(50U, _admin.GetImmunity(SteamId));

        _manager.Grant(SteamId, null);
        Assert.False(_admin.HasAdminData(SteamId));
    }

    [Fact]
    public void ChangedRoleReplacesThePreviousOne()
    {
        _manager.Grant(SteamId, "ADMIN");
        _manager.Grant(SteamId, "MODERATOR");

        Assert.Equal(["@css/kick"], _admin.Flags(SteamId));
        Assert.Equal(50U, _admin.GetImmunity(SteamId));
    }

    [Fact]
    public void RevokeKeepsPermissionsFromTheServersOwnAdminConfiguration()
    {
        _admin.AddPermissions(SteamId, ["@css/kick"]);
        _admin.SetImmunity(SteamId, 90);

        _manager.Grant(SteamId, "ADMIN");
        Assert.Equal(["@css/ban", "@css/kick"], _admin.Flags(SteamId));
        Assert.Equal(90U, _admin.GetImmunity(SteamId));

        _manager.Revoke(SteamId);
        Assert.Equal(["@css/kick"], _admin.Flags(SteamId));
        Assert.Equal(90U, _admin.GetImmunity(SteamId));
    }

    [Fact]
    public void UnknownRoleGrantsNothingAndRevokeAllUndoesEveryGrant()
    {
        _manager.Grant(SteamId, "STRANGER");
        Assert.False(_admin.HasAdminData(SteamId));

        _manager.Grant(SteamId, "MODERATOR");
        _manager.Grant(SteamId + 1, "ADMIN");
        _manager.RevokeAll();
        Assert.False(_admin.HasAdminData(SteamId));
        Assert.False(_admin.HasAdminData(SteamId + 1));
    }

    private sealed record AdminData(SortedSet<string> Flags, SortedSet<string> Groups, uint Immunity);

    private sealed class FakePlayerAdmin : IPlayerAdmin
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
}
