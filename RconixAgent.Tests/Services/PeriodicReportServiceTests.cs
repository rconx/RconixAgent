using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using RconixAgent.Config;
using RconixAgent.Game;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class PeriodicReportServiceTests : IDisposable
{
    private static readonly TimeSpan NoReportWait = TimeSpan.FromSeconds(1.5);

    private readonly AgentServer _server = new();
    private readonly GameThread _gameThread = new();
    private readonly FakeLogger _logger = new();
    private AgentWebSocketClient? _client;
    private PeriodicReportService? _service;

    [Fact]
    public async Task ReportsAreSentEveryIntervalOnceRegistered()
    {
        Start(reportIntervalSeconds: 1);
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        Stopwatch sinceRegistration = Stopwatch.StartNew();

        AgentMessage first = await connection.ReceiveAsync(MessageType.Report);
        Assert.True(sinceRegistration.Elapsed >= TimeSpan.FromMilliseconds(900), $"Reported after {sinceRegistration.Elapsed}");
        AgentMessage second = await connection.ReceiveAsync(MessageType.Report);

        Assert.True(second.MessageId > first.MessageId);
        ReportPayload? report = first.GetPayloadAsJson<ReportPayload>();
        Assert.NotNull(report);
        Assert.Equal("Xv8q-2LmT", report.RconPassword);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task ReportsAreNotSentWhenTheIntervalIsNotPositive(int reportIntervalSeconds)
    {
        Start(reportIntervalSeconds);
        using ServerConnection connection = await _server.AcceptRegisteredAsync();

        await connection.AssertNoMessageAsync(NoReportWait);
        _logger.AssertLogged(LogLevel.Information, $"Periodic reporting disabled (ReportIntervalSeconds = {reportIntervalSeconds})");
    }

    [Fact]
    public async Task ReportsStopWhenTheConnectionIsLostAndResumeOnceRegisteredAgain()
    {
        Start(reportIntervalSeconds: 1);
        using (ServerConnection first = await _server.AcceptRegisteredAsync())
        {
            await first.ReceiveAsync(MessageType.Report);
            first.Abort();
        }

        using ServerConnection second = await _server.AcceptAsync();
        AgentMessage connect = await second.ReceiveAsync(MessageType.Connect);
        await second.AssertNoMessageAsync(NoReportWait);
        await second.RespondAsync(connect, new ConnectResponse { Success = true });

        await second.ReceiveAsync(MessageType.Report);
    }

    [Fact]
    public async Task ReportsStopOnDispose()
    {
        Start(reportIntervalSeconds: 1);
        using ServerConnection connection = await _server.AcceptRegisteredAsync();
        await connection.ReceiveAsync(MessageType.Report);

        _service!.Dispose();

        await connection.AssertNoMessageAsync(NoReportWait);
    }

    private void Start(int reportIntervalSeconds)
    {
        AgentConfig config = new()
        {
            AuthToken = "token",
            ServerUrl = _server.Url,
            ReportIntervalSeconds = reportIntervalSeconds
        };
        IGameServer game = TestGameServer.Create(_gameThread);
        game.MapName.Returns("de_dust2");
        game.GetConVar("rcon_password").Returns("Xv8q-2LmT");
        StatsCollector statsCollector = new(game, config, "1.0.0", _logger);
        _client = new AgentWebSocketClient(config, statsCollector.GetConnectPayload, _logger)
        {
            ReconnectDelay = TimeSpan.FromSeconds(1)
        };
        _service = new PeriodicReportService(config, statsCollector, _client, game, _logger);

        _gameThread.StartWorldUpdates();
        _service.Start();
        _client.Start((_, _) => { });
    }

    public void Dispose()
    {
        _service?.Dispose();
        _client?.Dispose();
        _server.Dispose();
        _gameThread.Dispose();
    }
}
