using System;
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

            var handler = new FileCommandHandler(null!, config, string.Empty);

            // 1. Test ListFiles
            short listReqId = -101;
            var listReq = AgentMessage.CreateJson(listReqId, MessageType.ListFiles, new ListFilesRequest
            {
                Path = "csgo",
                Recursive = true
            });

            var listResp = await handler.ListFilesAsync(listReq);
            Assert.NotNull(listResp);
            Assert.Equal(listReqId, listResp.MessageId);
            Assert.Equal(MessageType.ListFiles, listResp.Type);

            var listData = listResp.GetPayloadAsJson<ListFilesResponse>();
            Assert.NotNull(listData);
            Assert.True(listData.Success);
            Assert.Contains(listData.Files, f => f.Name == "server.cfg" && !f.IsDirectory && f.Size == fileContent.Length);

            // 2. Test ReadFile (returns raw byte array)
            short readReqId = -102;
            var readReq = AgentMessage.CreateJson(readReqId, MessageType.ReadFile, new ReadFileRequest
            {
                Path = "csgo/cfg/server.cfg"
            });

            var readResp = await handler.ReadFileAsync(readReq);
            Assert.NotNull(readResp);
            Assert.Equal(readReqId, readResp.MessageId);
            Assert.Equal(MessageType.ReadFile, readResp.Type);
            Assert.Equal(fileContent, readResp.Payload);

            // 3. Test ReadFile Not Found
            short readNotFoundId = -103;
            var readNotFoundReq = AgentMessage.CreateJson(readNotFoundId, MessageType.ReadFile, new ReadFileRequest
            {
                Path = "non_existent.txt"
            });

            var notFoundResp = await handler.ReadFileAsync(readNotFoundReq);
            Assert.NotNull(notFoundResp);
            Assert.Equal(readNotFoundId, notFoundResp.MessageId);
            var errData = notFoundResp.GetPayloadAsJson<ReadFileErrorResponse>();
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
        string tempDir = Path.Combine(Path.GetTempPath(), "dispatcher_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var config = new AgentConfig { AllowedFileRoot = tempDir };
            var fileHandler = new FileCommandHandler(null!, config, string.Empty);
            var dispatcher = new MessageDispatcher(null!, fileHandler, NullLogger.Instance);

            short reqId = -500;
            var req = AgentMessage.CreateJson(reqId, MessageType.ListFiles, new ListFilesRequest { Path = "" });

            var resp = await dispatcher.DispatchAsync(req);
            Assert.NotNull(resp);
            Assert.Equal(reqId, resp.MessageId);
            Assert.Equal(MessageType.ListFiles, resp.Type);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, true);
            }
        }
    }
}
