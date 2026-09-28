using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using RconixAgent.Config;
using RconixAgent.Handlers;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using Xunit;

namespace RconixAgent.Tests;

public class HandlerTests
{
    [Fact]
    public async Task Test_FileCommandHandler_ListFiles_And_ReadFile()
    {
        // Setup temporary directory structure for testing
        string tempDir = Path.Combine(Path.GetTempPath(), "cssharp_agent_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string subDir = Path.Combine(tempDir, "csgo", "cfg");
            Directory.CreateDirectory(subDir);

            string testFile = Path.Combine(subDir, "server.cfg");
            byte[] fileContent = Encoding.UTF8.GetBytes("hostname \"My CS2 Server\"\nmp_roundtime 2\n");
            await File.WriteAllBytesAsync(testFile, fileContent);

            var config = new AgentConfig
            {
                AllowedFileRoot = tempDir
            };

            var handler = new FileCommandHandler(null!, config);

            // 1. Test ListFiles
            int listReqId = -101;
            var listReq = AgentMessage.CreateJson(listReqId, MessageType.ListFiles, new ListFilesRequest
            {
                Path = "csgo",
                Recursive = true
            });

            var listResp = await handler.HandleAsync(listReq);
            Assert.NotNull(listResp);
            Assert.Equal(listReqId, listResp.MessageId);
            Assert.Equal(MessageType.ListFilesResponse, listResp.Type);

            var listData = listResp.GetPayloadAsJson<ListFilesResponse>();
            Assert.NotNull(listData);
            Assert.True(listData.Success);
            Assert.Contains(listData.Files, f => f.Name == "server.cfg" && !f.IsDirectory && f.Size == fileContent.Length);

            // 2. Test ReadFile (returns raw byte array)
            int readReqId = -102;
            var readReq = AgentMessage.CreateJson(readReqId, MessageType.ReadFile, new ReadFileRequest
            {
                Path = "csgo/cfg/server.cfg"
            });

            var readResp = await handler.HandleAsync(readReq);
            Assert.NotNull(readResp);
            Assert.Equal(readReqId, readResp.MessageId);
            Assert.Equal(MessageType.ReadFileResponse, readResp.Type);
            Assert.Equal(fileContent, readResp.Payload);

            // 3. Test ReadFile Not Found
            int readNotFoundId = -103;
            var readNotFoundReq = AgentMessage.CreateJson(readNotFoundId, MessageType.ReadFile, new ReadFileRequest
            {
                Path = "non_existent.txt"
            });

            var notFoundResp = await handler.HandleAsync(readNotFoundReq);
            Assert.NotNull(notFoundResp);
            Assert.Equal(readNotFoundId, notFoundResp.MessageId);
            var errData = notFoundResp.GetPayloadAsJson<ReadFileResponse>();
            Assert.NotNull(errData);
            Assert.False(errData.Success);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public async Task Test_MessageDispatcher_Routing()
    {
        var dispatcher = new MessageDispatcher(NullLogger.Instance);

        string tempDir = Path.Combine(Path.GetTempPath(), "dispatcher_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var config = new AgentConfig { AllowedFileRoot = tempDir };
            var fileHandler = new FileCommandHandler(null!, config);
            dispatcher.RegisterHandler(fileHandler);

            int reqId = -500;
            var req = AgentMessage.CreateJson(reqId, MessageType.ListFiles, new ListFilesRequest { Path = "" });

            var resp = await dispatcher.DispatchAsync(req);
            Assert.NotNull(resp);
            Assert.Equal(reqId, resp.MessageId);
            Assert.Equal(MessageType.ListFilesResponse, resp.Type);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }

    [Fact]
    public void Test_LoadPlugin_BinaryPayload_Format()
    {
        // Test parsing of binary payload: [2 bytes name length][UTF-8 name][DLL bytes]
        string pluginName = "CustomPlugin";
        byte[] nameBytes = Encoding.UTF8.GetBytes(pluginName);
        byte[] dummyDll = new byte[] { 0x4D, 0x5A, 0x90, 0x00, 0x03 }; // MZ header

        byte[] payload = new byte[2 + nameBytes.Length + dummyDll.Length];
        BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(0, 2), (ushort)nameBytes.Length);
        nameBytes.CopyTo(payload.AsSpan(2));
        dummyDll.CopyTo(payload.AsSpan(2 + nameBytes.Length));

        var msg = AgentMessage.CreateBinary(-300, MessageType.LoadPlugin, payload);

        // Verify deserialization of this structure
        ushort len = BinaryPrimitives.ReadUInt16BigEndian(msg.Payload.AsSpan(0, 2));
        Assert.Equal(nameBytes.Length, len);

        string extractedName = Encoding.UTF8.GetString(msg.Payload, 2, len);
        Assert.Equal(pluginName, extractedName);

        byte[] extractedDll = msg.Payload[(2 + len)..];
        Assert.Equal(dummyDll, extractedDll);
    }
}
