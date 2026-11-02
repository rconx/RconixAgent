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
    public async Task LostConnectionRevokesEveryGrantedRole()
    {
        _manager.Grant(SteamId, "MODERATOR");
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig(), _manager);
        Assert.True(_admin.HasAdminData(SteamId));

        await agent.CloseAsync();
        await agent.RanOnMainThread;

        Assert.False(_admin.HasAdminData(SteamId));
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
}
