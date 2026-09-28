using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using Microsoft.Extensions.Logging;
using RconixAgent.Config;
using RconixAgent.Protocol;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;

namespace RconixAgent.Handlers;

/// <summary>
/// Handles LIST_FILES and READ_FILE messages with directory confinement security.
/// </summary>
public sealed class FileCommandHandler
{
    private readonly BasePlugin _plugin;
    private readonly AgentConfig _config;
    private readonly AgentWebSocketClient _wsClient;
    private readonly string _gameDirectory;

    public FileCommandHandler(BasePlugin plugin, AgentConfig config, AgentWebSocketClient wsClient, string gameDirectory)
    {
        _plugin = plugin;
        _config = config;
        _wsClient = wsClient;
        _gameDirectory = gameDirectory;
    }

    public void HandleListFiles(AgentMessage message)
    {
        var req = message.GetPayloadAsJsonSafe<ListFilesRequest>();
        if (req == null)
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Failed to parse the request"
            }));
            return;
        }

        string requestedPath = req.Path ?? string.Empty;
        bool recursive = req.Recursive;

        string root = GetAllowedRoot();
        string? targetPath = ResolveSafePath(root, requestedPath);

        if (targetPath == null)
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Access denied: Path is outside allowed directory."
            }));
            return;
        }

        if (!Directory.Exists(targetPath))
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Directory not found."
            }));
            return;
        }

        try
        {
            var items = new List<FileItem>();
            var searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            var dirInfo = new DirectoryInfo(targetPath);
            foreach (var dir in dirInfo.GetDirectories("*", searchOption))
            {
                items.Add(new FileItem
                {
                    Name = dir.Name,
                    Path = Path.GetRelativePath(root, dir.FullName).Replace('\\', '/'),
                    IsDirectory = true,
                    Size = 0,
                    LastModified = new DateTimeOffset(dir.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                });
            }

            foreach (var file in dirInfo.GetFiles("*", searchOption))
            {
                items.Add(new FileItem
                {
                    Name = file.Name,
                    Path = Path.GetRelativePath(root, file.FullName).Replace('\\', '/'),
                    IsDirectory = false,
                    Size = file.Length,
                    LastModified = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                });
            }

            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = true,
                Files = items
            }));
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to list files in: {Path}", targetPath);
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = ex.Message
            }));
        }
    }

    public async Task HandleReadFile(AgentMessage message)
    {
        string? requestedPath = message.GetPayloadAsJsonSafe<ReadFileRequest>()?.Path;
        if (requestedPath == null)
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Error = "Failed to parse the request."
            }));
            return;
        }

        string root = GetAllowedRoot();
        string? targetPath = ResolveSafePath(root, requestedPath);

        if (targetPath == null)
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Error = "Access denied: Path is outside allowed directory."
            }));
            return;
        }

        if (!File.Exists(targetPath))
        {
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Error = "File not found."
            }));
            return;
        }

        try
        {
            // Transmit file content as raw binary bytes in the message body
            byte[] fileBytes = await File.ReadAllBytesAsync(targetPath).ConfigureAwait(false);
            _ = _wsClient.SendAsync(AgentMessage.CreateBinary(message.MessageId, MessageType.ReadFile, fileBytes));
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to read file: {Path}", targetPath);
            _ = _wsClient.SendAsync(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Error = ex.Message
            }));
        }
    }

    public string GetAllowedRoot()
    {
        if (!string.IsNullOrWhiteSpace(_config.AllowedFileRoot) && Directory.Exists(_config.AllowedFileRoot))
        {
            return Path.GetFullPath(_config.AllowedFileRoot);
        }

        if (!string.IsNullOrWhiteSpace(_gameDirectory) && Directory.Exists(_gameDirectory))
        {
            return Path.GetFullPath(_gameDirectory);
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(Server.GameDirectory))
            {
                return Path.GetFullPath(Server.GameDirectory);
            }
        }
        catch
        {
            // Ignore
        }

        return Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
    }

    public static string? ResolveSafePath(string root, string relativeOrAbsolutePath)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolutePath))
        {
            return root;
        }

        // Normalize directory separators across platforms
        string normalized = relativeOrAbsolutePath.Replace('\\', '/');

        string fullPath;
        if (Path.IsPathRooted(normalized))
        {
            fullPath = Path.GetFullPath(normalized);
        }
        else
        {
            fullPath = Path.GetFullPath(Path.Combine(root, normalized.TrimStart('/')));
        }

        string fullRoot = Path.GetFullPath(root);
        string rootWithSep = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
            fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return fullPath;
        }

        return null;
    }
}
