using System.Text;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;

namespace RconixAgent.Tests;

public sealed class HandlerTests
{
    [Fact]
    public async Task ListsAndReadsFilesThroughTheCurrentDispatcher()
    {
        string root = Path.Combine(Path.GetTempPath(), "rconix-handler-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "csgo", "cfg"));
        try
        {
            byte[] content = Encoding.UTF8.GetBytes("hostname \"My CS2 Server\"\nmp_roundtime 2\n");
            await File.WriteAllBytesAsync(Path.Combine(root, "csgo", "cfg", "server.cfg"), content);
            using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig { AllowedFileRoot = root }, root);
            AgentMessage listed = await agent.RequestAsync(MessageType.ListFiles,
                new ListFilesRequest { Path = "csgo", Recursive = true });
            ListFilesResponse? files = listed.GetPayloadAsJson<ListFilesResponse>();
            Assert.NotNull(files);
            Assert.True(files.Success);
            Assert.Contains(files.Files, file => file.Name == "server.cfg" && !file.IsDirectory && file.Size == content.Length);
            AgentMessage read = await agent.RequestAsync(MessageType.ReadFile,
                new ReadFileRequest { Path = "csgo/cfg/server.cfg" });
            Assert.Equal(MessageType.ReadFile, read.Type);
            Assert.Equal(content, read.Payload);
            AgentMessage missing = await agent.RequestAsync(MessageType.ReadFile,
                new ReadFileRequest { Path = "missing.txt" });
            Assert.Equal(MessageType.ReadFileError, missing.Type);
            Assert.Equal("File not found.", missing.GetPayloadAsJson<ReadFileErrorResponse>()!.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task RoutesConsoleRequestsAndSendsBinaryConsoleRecords()
    {
        string root = Path.GetTempPath();
        using AgentConnection agent = await AgentConnection.OpenAsync(new AgentConfig(), root);
        await agent.SendAsync(AgentMessage.CreateJson(-1, MessageType.SendConsoleLogs, new { duration = 45 }));
        await agent.RequestAsync(MessageType.ListFiles, new ListFilesRequest { Path = "missing-directory-" + Guid.NewGuid() });
        agent.Capture("native server output é\n");
        AgentMessage log = await agent.ReceiveAsync();
        Assert.Equal(MessageType.ConsoleLog, log.Type);
        Assert.Equal("native server output é\n", Encoding.UTF8.GetString(log.Payload.AsSpan(4)));
        Assert.InRange(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(log.Payload),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 1, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
}
