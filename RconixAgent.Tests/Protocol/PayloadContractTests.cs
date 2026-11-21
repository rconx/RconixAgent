using System.Text;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Tests.Protocol;

/// <summary>
/// The JSON the agent and the server exchange; a change here breaks the server.
/// </summary>
public sealed class PayloadContractTests
{
    private const string PlayerJson =
        """{"slot":3,"nickname":"PlayerOne","steam_id":76561198000000001,"is_bot":false,"ping":25,"connected_at":1792300000000,"kills":10,"assists":2,"deaths":3,"team":"CT","ip_address":"198.51.100.7"}""";
    private const string PluginJson =
        """{"name":"RconixAgent","version":"1.0.0","author":"rconix","description":"Agent","path":"/plugins/RconixAgent/RconixAgent.dll"}""";
    private const string MemoryJson =
        """{"total_memory":8589934592,"working_set_bytes":104857600}""";
    private const string EmptyMemoryJson =
        """{"total_memory":0,"working_set_bytes":0}""";

    [Fact]
    public void ConnectPayload()
    {
        ConnectPayload payload = new()
        {
            AuthToken = "token",
            AgentVersion = "1.0.0",
            CounterStrikeVersion = "1.40.4.1",
            CounterStrikeSharpVersion = "1.0.360",
            MetamodVersion = "2.0.0-dev+1313",
            MaxPlayersLimit = 32,
            Map = "de_mirage",
            WorkshopMaps = [new WorkshopMapInfo { WorkshopId = 3625695743, Title = "de_sneid", Maps = ["de_sneid"] }],
            Hostname = "Rconix #1",
            ServerIp = "203.0.113.5",
            Port = 27015,
            RconManagementEnabled = true,
            RconPassword = "Xv8q-2LmT",
            CpuUsage = 12.5,
            MemoryInfo = Memory(),
            Round = RoundInfo.FromRoundsPlayed(4, 3, 1),
            Players = [Player()],
            Plugins = [Plugin()]
        };

        AssertJson(
            "{\"auth_token\":\"token\",\"agent_version\":\"1.0.0\",\"cs_version\":\"1.40.4.1\",\"cssharp_version\":\"1.0.360\"," +
            "\"metamod_version\":\"2.0.0-dev\\u002B1313\",\"max_players_limit\":32,\"map\":\"de_mirage\",\"workshop_maps\":[{\"workshop_id\":3625695743,\"title\":\"de_sneid\",\"maps\":[\"de_sneid\"]}],\"hostname\":\"Rconix #1\"," +
            "\"server_ip\":\"203.0.113.5\",\"server_port\":27015,\"rcon_management_enabled\":true,\"rcon_password\":\"Xv8q-2LmT\"," +
            "\"cpu_usage\":12.5,\"memory_info\":" + MemoryJson + ",\"round\":{\"number\":5,\"ct_score\":3,\"t_score\":1}," +
            "\"players\":[" + PlayerJson + "],\"plugins\":[" + PluginJson + "]}",
            MessageType.Connect, payload);
    }

    [Fact]
    public void ConnectPayloadWithoutOptionalValues()
    {
        ConnectPayload payload = new() { AuthToken = "token", AgentVersion = "1.0.0" };

        AssertJson(
            "{\"auth_token\":\"token\",\"agent_version\":\"1.0.0\",\"max_players_limit\":0,\"workshop_maps\":[],\"rcon_management_enabled\":false," +
            "\"cpu_usage\":0,\"memory_info\":" + EmptyMemoryJson + ",\"players\":[],\"plugins\":[]}",
            MessageType.Connect, payload);
    }

    [Fact]
    public void ReportPayload()
    {
        ReportPayload payload = new()
        {
            IsHibernating = false,
            CpuUsage = 3.25,
            MemoryInfo = Memory(),
            MaxPlayersLimit = 10,
            Map = "de_dust2",
            WorkshopMaps = [new WorkshopMapInfo { WorkshopId = 3070346180 }],
            Hostname = "Rconix #1",
            ServerIp = "203.0.113.5",
            TickStats = new TickStatsInfo
            {
                Count = 3840,
                Late = 2,
                WorkSumUs = 9600000,
                WorkMaxUs = 14200,
                WorkHistogram = [0, 12, 900, 1800, 800, 250, 60, 15, 2, 1]
            },
            Round = RoundInfo.FromRoundsPlayed(12, 7, 5),
            Network = new NetworkInfo { InBytes = 5_000_000_000, OutBytes = 8_000_000_000 },
            RconPassword = "",
            Players = [Player()],
            Plugins = [Plugin()]
        };

        AssertJson(
            "{\"is_hibernating\":false,\"cpu_usage\":3.25,\"memory_info\":" + MemoryJson + ",\"max_players_limit\":10," +
            "\"map\":\"de_dust2\",\"workshop_maps\":[{\"workshop_id\":3070346180,\"maps\":[]}],\"hostname\":\"Rconix #1\",\"server_ip\":\"203.0.113.5\",\"tick_stats\":{\"count\":3840,\"late\":2,\"work_sum_us\":9600000,\"work_max_us\":14200," +
            "\"work_histogram\":[0,12,900,1800,800,250,60,15,2,1]},\"round\":{\"number\":13,\"ct_score\":7,\"t_score\":5}," +
            "\"network\":{\"in_bytes\":5000000000,\"out_bytes\":8000000000},\"rcon_password\":\"\"," +
            "\"players\":[" + PlayerJson + "],\"plugins\":[" + PluginJson + "]}",
            MessageType.Report, payload);
    }

    [Fact]
    public void ReportPayloadWithoutOptionalValuesStillTellsTheHibernationStateIsUnknown()
    {
        ReportPayload payload = new() { Players = [], Plugins = [] };

        AssertJson(
            "{\"is_hibernating\":null,\"cpu_usage\":0,\"memory_info\":" + EmptyMemoryJson +
            ",\"max_players_limit\":0,\"workshop_maps\":[],\"players\":[],\"plugins\":[]}",
            MessageType.Report, payload);
    }

    [Fact]
    public void BotPlayerHasNoSteamId()
    {
        PlayerInfo bot = new() { Slot = 1, Nickname = "Albert", IsBot = true, Team = PlayerTeam.T };

        AssertJson(
            """{"slot":1,"nickname":"Albert","steam_id":0,"is_bot":true,"ping":0,"connected_at":0,"kills":0,"assists":0,"deaths":0,"team":"T"}""",
            MessageType.Report, bot);
    }

    [Fact]
    public void PlayerConnectPayload()
    {
        PlayerConnectedEventPayload payload = new()
        {
            Slot = 2,
            Nickname = "PlayerOne",
            SteamId = 76561198000000001,
            IpAddress = "198.51.100.7:27005",
            Ping = 25,
            Team = PlayerTeam.SPECTATOR,
            Timestamp = 1792300000000
        };

        AssertJson(
            """{"slot":2,"nickname":"PlayerOne","steam_id":76561198000000001,"is_bot":false,"ip_address":"198.51.100.7:27005","ping":25,"team":"SPECTATOR","timestamp":1792300000000}""",
            MessageType.PlayerConnect, payload);
    }

    [Fact]
    public void PlayerDisconnectPayloadSendsTheReasonAsANumber()
    {
        PlayerDisconnectedEventPayload payload = new() { Slot = 7, Reason = 55, Timestamp = 1792300000000 };

        AssertJson("""{"slot":7,"reason":55,"timestamp":1792300000000}""", MessageType.PlayerDisconnect, payload);
    }

    [Theory]
    [InlineData(PlayerChatType.ALL)]
    [InlineData(PlayerChatType.TEAM)]
    public void PlayerChatPayload(string chatType)
    {
        PlayerChatMessagePayload payload = new()
        {
            SteamId = 76561198000000001,
            Nickname = "PlayerOne",
            Team = PlayerTeam.CT,
            ChatType = chatType,
            Message = "gg",
            Timestamp = 1792300000000
        };

        AssertJson(
            $$"""{"steam_id":76561198000000001,"nickname":"PlayerOne","team":"CT","chat_type":"{{chatType}}","message":"gg","timestamp":1792300000000}""",
            MessageType.PlayerChat, payload);
    }

    [Fact]
    public void PlayerChatPayloadDefaultsToAllChatWithoutATeam()
    {
        PlayerChatMessagePayload payload = new() { Message = "gg" };

        AssertJson("""{"steam_id":0,"team":"NONE","chat_type":"ALL","message":"gg","timestamp":0}""", MessageType.PlayerChat, payload);
    }

    [Theory]
    [InlineData(0, 0, 0, 1)]
    [InlineData(12, 7, 5, 13)]
    public void RoundStartPayloadNumbersTheRoundInProgress(int roundsPlayed, int ctScore, int tScore, int number)
    {
        AssertJson($$"""{"number":{{number}},"ct_score":{{ctScore}},"t_score":{{tScore}}}""",
            MessageType.RoundStart, RoundInfo.FromRoundsPlayed(roundsPlayed, ctScore, tScore));
    }

    [Fact]
    public void SetRconPasswordResponses()
    {
        AssertJson("""{"success":true}""", MessageType.SetRconPassword, new SetRconPasswordResponse { Success = true });
        AssertJson("""{"success":false,"error":"Failed"}""", MessageType.SetRconPassword,
            new SetRconPasswordResponse { Error = "Failed" });
    }

    [Fact]
    public void ConnectResponseIsReadWithItsRedirect()
    {
        ConnectResponse? response = Read<ConnectResponse>(
            """{"success":false,"message":"Please, change the server URL","redirect_url":"wss://fra.agent.rconix.gg/cs2/cssharp","should_reconnect":true,"new_field":{"nested":[1,2]}}""");

        Assert.NotNull(response);
        Assert.False(response.Success);
        Assert.Equal("Please, change the server URL", response.Message);
        Assert.Equal("wss://fra.agent.rconix.gg/cs2/cssharp", response.RedirectUrl);
        Assert.True(response.ShouldReconnect);
    }

    [Fact]
    public void ConnectResponseWithoutOptionalValuesIsAFailureWithoutReconnect()
    {
        ConnectResponse? response = Read<ConnectResponse>("{}");

        Assert.NotNull(response);
        Assert.False(response.Success);
        Assert.Null(response.Message);
        Assert.Null(response.RedirectUrl);
        Assert.False(response.ShouldReconnect);
    }

    [Theory]
    [InlineData("""{"steam_id":76561198000000001,"reason":"BANNED"}""", KickReason.BANNED)]
    [InlineData("""{"steam_id":76561198000000001,"reason":"TEMP_BAN"}""", "TEMP_BAN")]
    [InlineData("""{"steam_id":76561198000000001}""", null)]
    public void KickPlayerRequestKeepsTheReasonAsSent(string json, string? reason)
    {
        KickPlayerRequest? request = Read<KickPlayerRequest>(json);

        Assert.NotNull(request);
        Assert.Equal(76561198000000001UL, request.SteamId);
        Assert.Equal(reason, request.Reason);
    }

    [Theory]
    [InlineData("""{"steam_id":76561198000000001,"reason":"BANNED","expires_at":1792300000000}""", 1792300000000L)]
    [InlineData("""{"steam_id":76561198000000001,"reason":"BANNED","expires_at":null}""", null)]
    [InlineData("""{"steam_id":76561198000000001,"reason":"KICKED"}""", null)]
    public void KickPlayerRequestReadsWhenTheBanExpires(string json, long? expiresAt)
    {
        Assert.Equal(expiresAt, Read<KickPlayerRequest>(json)?.ExpiresAt);
    }

    [Theory]
    [InlineData("""{"steam_id":76561198000000001,"role":"MODERATOR"}""", "MODERATOR")]
    [InlineData("""{"steam_id":76561198000000001,"role":null}""", null)]
    public void GrantRoleRequestKeepsTheRoleAsSent(string json, string? role)
    {
        GrantRoleRequest? request = Read<GrantRoleRequest>(json);

        Assert.NotNull(request);
        Assert.Equal(76561198000000001UL, request.SteamId);
        Assert.Equal(role, request.Role);
    }

    [Fact]
    public void GrantRoleRequestReadsTheLanguage()
    {
        GrantRoleRequest? request = Read<GrantRoleRequest>("""{"steam_id":76561198000000001,"role":"ADMIN","language":"ru"}""");

        Assert.Equal("ru", request?.Language);
    }

    [Fact]
    public void SetRconPasswordRequestIsRead()
    {
        Assert.Equal("Xv8q-2LmT", Read<SetRconPasswordRequest>("""{"password":"Xv8q-2LmT"}""")?.Password);
    }

    [Fact]
    public void AdminKickPlayerRequest()
    {
        AdminKickPlayerRequest request = new()
        {
            ActorSteamId = 76561198000000002,
            ActorNickname = "AdminOne",
            SteamId = 76561198000000001,
            Nickname = "PlayerOne"
        };

        AssertJson(
            """{"actor_steam_id":76561198000000002,"actor_nickname":"AdminOne","steam_id":76561198000000001,"nickname":"PlayerOne"}""",
            MessageType.AdminKickPlayer, request);
    }

    [Fact]
    public void AdminKickPlayerResponseIsRead()
    {
        Assert.True(Read<AdminKickPlayerResponse>("""{"success":true}""")!.Success);
        Assert.False(Read<AdminKickPlayerResponse>("""{"success":false}""")!.Success);
    }

    [Fact]
    public void AdminBanPlayerRequest()
    {
        AdminBanPlayerRequest request = new()
        {
            ActorSteamId = 76561198000000002,
            ActorNickname = "AdminOne",
            SteamId = 76561198000000001,
            Nickname = "PlayerOne",
            DurationSeconds = 86400,
            Reason = "Cheating"
        };

        AssertJson(
            """{"actor_steam_id":76561198000000002,"actor_nickname":"AdminOne","steam_id":76561198000000001,"nickname":"PlayerOne","duration_seconds":86400,"reason":"Cheating"}""",
            MessageType.AdminBanPlayer, request);
    }

    [Fact]
    public void AdminBanPlayerRequestFromTheServerConsoleWithoutAReason()
    {
        AdminBanPlayerRequest request = new() { SteamId = 76561198000000001, Nickname = "PlayerOne" };

        AssertJson("""{"actor_steam_id":0,"steam_id":76561198000000001,"nickname":"PlayerOne","duration_seconds":0}""",
            MessageType.AdminBanPlayer, request);
    }

    [Fact]
    public void AdminBanPlayerRequestOfAPlayerWhoIsNotOnTheServerSendsANullNickname()
    {
        AdminBanPlayerRequest request = new() { ActorSteamId = 76561198000000002, SteamId = 76561198000000001, DurationSeconds = 3600 };

        AssertJson(
            """{"actor_steam_id":76561198000000002,"steam_id":76561198000000001,"nickname":null,"duration_seconds":3600}""",
            MessageType.AdminBanPlayer, request);
    }

    [Fact]
    public void AdminBanPlayerResponsesAreRead()
    {
        AdminBanPlayerResponse? banned = Read<AdminBanPlayerResponse>("""{"success":true,"error":null,"expires_at":1792300000000}""");
        Assert.True(banned!.Success);
        Assert.Null(banned.Error);
        Assert.Equal(1792300000000, banned.ExpiresAt);

        AdminBanPlayerResponse? refused = Read<AdminBanPlayerResponse>("""{"success":false,"error":"ALREADY_BANNED","expires_at":null}""");
        Assert.False(refused!.Success);
        Assert.Equal(BanPlayerError.AlreadyBanned, refused.Error);
        Assert.Null(refused.ExpiresAt);
    }

    [Fact]
    public void DisconnectPayloadCarriesTheReason()
    {
        AssertJson("""{"reason":"PLUGIN_RELOADED"}""", MessageType.Disconnect,
            new DisconnectPayload { Reason = DisconnectReason.PluginReloaded });
    }

    [Fact]
    public void MapChangePayloadCarriesTheMap()
    {
        AssertJson("""{"map":"de_ancient"}""", MessageType.MapChange, new MapChangePayload { Map = "de_ancient" });
    }

    private static void AssertJson<T>(string expected, MessageType type, T payload) =>
        Assert.Equal(expected, AgentMessage.CreateJson(1, type, payload).GetPayloadAsString());

    private static T? Read<T>(string json) =>
        new AgentMessage(-1, MessageType.Connect, Encoding.UTF8.GetBytes(json)).GetPayloadAsJson<T>();

    private static MemoryInfo Memory() => new()
    {
        TotalMemory = 8589934592,
        WorkingSetBytes = 104857600
    };

    private static PlayerInfo Player() => new()
    {
        Slot = 3,
        Nickname = "PlayerOne",
        SteamId = 76561198000000001,
        Ping = 25,
        ConnectedAt = 1792300000000,
        Kills = 10,
        Assists = 2,
        Deaths = 3,
        Team = PlayerTeam.CT,
        IpAddress = "198.51.100.7"
    };

    private static PluginInfo Plugin() => new()
    {
        Name = "RconixAgent",
        Version = "1.0.0",
        Author = "rconix",
        Description = "Agent",
        Path = "/plugins/RconixAgent/RconixAgent.dll"
    };
}
