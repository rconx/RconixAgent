using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Entities;
using RconixAgent.Config;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

/// <summary>
/// Uses CounterStrikeSharp's own AdminManager, so that grants are checked against the admin data the server uses.
/// </summary>
[Collection(AdminManagerCollection.Name)]
public sealed class PlayerRoleManagerTests : IDisposable
{
    private const ulong SteamId = 76561198000001001;
    private const ulong OtherSteamId = 76561198000001002;
    private static readonly SteamID Player = new(SteamId);
    private static readonly SteamID OtherPlayer = new(OtherSteamId);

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
        _manager = new PlayerRoleManager(config);
    }

    [Fact]
    public void PlayerWithoutAdminDataGetsTheFlagsGroupsAndImmunityOfTheRole()
    {
        _manager.Grant(SteamId, "MODERATOR");

        Assert.Equal(["@css/kick"], Flags(Player));
        Assert.Equal(["#css/moderators"], Groups(Player));
        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
        Assert.True(AdminManager.PlayerHasPermissions(Player, "@css/kick"));
        Assert.False(AdminManager.PlayerHasPermissions(Player, "@css/ban"));
    }

    [Fact]
    public void RoleWithOnlyImmunityIsGrantedToAPlayerWithoutAdminData()
    {
        _manager.Grant(SteamId, "VIEWER");

        Assert.Empty(Flags(Player));
        Assert.Equal(25U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void OwnerHasEveryPermissionByDefault()
    {
        _manager.Grant(SteamId, "OWNER");

        Assert.True(AdminManager.PlayerHasPermissions(Player, "@css/root"));
        Assert.True(AdminManager.PlayerHasPermissions(Player, "@css/ban", "@css/rcon"));
        Assert.Equal(100U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void RevokeRemovesTheAdminDataCreatedForTheRole()
    {
        _manager.Grant(SteamId, "MODERATOR");

        Assert.True(_manager.Revoke(SteamId));

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
    }

    [Fact]
    public void AdminGetsOnlyTheMissingPermissionsAndKeepsTheirOwnOnRevoke()
    {
        AdminManager.AddPlayerPermissions(Player, "@css/kick", "@css/generic");
        AdminManager.SetPlayerImmunity(Player, 90);

        _manager.Grant(SteamId, "ADMIN");
        Assert.Equal(["@css/ban", "@css/generic", "@css/kick"], Flags(Player));
        Assert.Equal(90U, AdminManager.GetPlayerImmunity(Player));

        _manager.Revoke(SteamId);
        Assert.Equal(["@css/generic", "@css/kick"], Flags(Player));
        Assert.Equal(90U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void AdminIsAddedToTheGroupsOfTheRoleUntilRevoke()
    {
        AdminManager.AddPlayerPermissions(Player, "@css/generic");

        _manager.Grant(SteamId, "MODERATOR");
        Assert.True(AdminManager.PlayerInGroup(Player, "#css/moderators"));

        _manager.Revoke(SteamId);
        Assert.False(AdminManager.PlayerInGroup(Player, "#css/moderators"));
        Assert.Equal(["@css/generic"], Flags(Player));
    }

    [Fact]
    public void AdminKeepsTheGroupsTheyAreAlreadyIn()
    {
        AdminManager.AddPlayerToGroup(Player, "#css/moderators");

        _manager.Grant(SteamId, "MODERATOR");
        _manager.Revoke(SteamId);

        Assert.True(AdminManager.PlayerInGroup(Player, "#css/moderators"));
    }

    [Fact]
    public void ImmunityRaisedByTheRoleIsRestoredOnRevoke()
    {
        AdminManager.AddPlayerPermissions(Player, "@css/generic");
        AdminManager.SetPlayerImmunity(Player, 10);

        _manager.Grant(SteamId, "ADMIN");
        Assert.Equal(75U, AdminManager.GetPlayerImmunity(Player));

        _manager.Revoke(SteamId);
        Assert.Equal(10U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void NewRoleReplacesThePreviousOne()
    {
        _manager.Grant(SteamId, "ADMIN");

        _manager.Grant(SteamId, "MODERATOR");

        Assert.Equal(["@css/kick"], Flags(Player));
        Assert.Equal(["#css/moderators"], Groups(Player));
        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
    }

    [Theory]
    [InlineData("MODERATOR", true)]
    [InlineData("OWNER", true)]
    [InlineData("STRANGER", false)]
    [InlineData("moderator", false)]
    public void RolesAreKnownOnlyWithConfiguredPermissions(string role, bool known)
    {
        Assert.Equal(known, _manager.IsKnownRole(role));
    }

    [Fact]
    public void UnknownRoleIsNotGrantedAndKeepsThePreviousOne()
    {
        _manager.Grant(SteamId, "MODERATOR");

        Assert.Throws<ArgumentException>(() => _manager.Grant(SteamId, "STRANGER"));

        Assert.Equal(50U, AdminManager.GetPlayerImmunity(Player));
    }

    [Fact]
    public void RevokeLeavesPlayersWithoutAGrantedRoleUntouched()
    {
        AdminManager.AddPlayerPermissions(Player, "@css/generic");
        _manager.Grant(OtherSteamId, "MODERATOR");

        Assert.False(_manager.Revoke(SteamId));

        Assert.Equal(["@css/generic"], Flags(Player));
    }

    [Fact]
    public void RoleIsRevokedOnlyOnce()
    {
        _manager.Grant(SteamId, "MODERATOR");
        _manager.Revoke(SteamId);
        AdminManager.AddPlayerPermissions(Player, "@css/generic");

        Assert.False(_manager.Revoke(SteamId));

        Assert.Equal(["@css/generic"], Flags(Player));
    }

    [Fact]
    public void RevokeAllRevokesTheRolesOfEveryPlayer()
    {
        _manager.Grant(SteamId, "MODERATOR");
        _manager.Grant(OtherSteamId, "ADMIN");

        Assert.Equal([SteamId, OtherSteamId], _manager.RevokeAll().Order());

        Assert.Null(AdminManager.GetPlayerAdminData(Player));
        Assert.Null(AdminManager.GetPlayerAdminData(OtherPlayer));
        Assert.Empty(_manager.RevokeAll());
    }

    private static string[] Flags(SteamID player) =>
        [.. AdminManager.GetPlayerAdminData(player)!.GetAllFlags().Order(StringComparer.Ordinal)];

    private static string[] Groups(SteamID player) =>
        [.. AdminManager.GetPlayerAdminData(player)!.Groups.Order(StringComparer.Ordinal)];

    public void Dispose()
    {
        AdminManager.RemovePlayerAdminData(Player);
        AdminManager.RemovePlayerAdminData(OtherPlayer);
    }
}
