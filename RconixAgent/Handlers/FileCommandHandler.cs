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
    private readonly AgentWebSocketClient _wsClient;
    private readonly string _allowedRoot;

    public FileCommandHandler(BasePlugin plugin, AgentConfig config, AgentWebSocketClient wsClient, string gameDirectory)
    {
        _plugin = plugin;
        _wsClient = wsClient;
        _allowedRoot = GetAllowedRoot(config, gameDirectory);
    }

    public void HandleListFiles(AgentMessage message)
    {
        ListFilesRequest? req = message.GetPayloadAsJsonSafe<ListFilesRequest>();
        if (req == null)
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Failed to parse the request"
            }));
            return;
        }

        string requestedPath = req.Path ?? string.Empty;
        bool recursive = req.Recursive;

        string? targetPath = ResolveSafePath(requestedPath);

        if (targetPath == null)
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Access denied: Path is outside allowed directory."
            }));
            return;
        }

        if (!Directory.Exists(targetPath))
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = "Directory not found."
            }));
            return;
        }

        try
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = true,
                Files = ListDirectory(targetPath, recursive)
            }));
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to list files in: {Path}", targetPath);
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Error = ex.Message
            }));
        }
    }

    /// <summary>
    /// Lists the directories and files under the given path, with paths relative to the allowed root.
    /// </summary>
    private List<FileItem> ListDirectory(string targetPath, bool recursive)
    {
        List<FileItem> items = new List<FileItem>();
        SearchOption searchOption = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        DirectoryInfo dirInfo = new DirectoryInfo(targetPath);
        foreach (DirectoryInfo dir in dirInfo.GetDirectories("*", searchOption))
        {
            items.Add(new FileItem
            {
                Name = dir.Name,
                Path = Path.GetRelativePath(_allowedRoot, dir.FullName).Replace('\\', '/'),
                IsDirectory = true,
                Size = 0,
                LastModified = new DateTimeOffset(dir.LastWriteTimeUtc).ToUnixTimeMilliseconds()
            });
        }

        foreach (FileInfo file in dirInfo.GetFiles("*", searchOption))
        {
            items.Add(new FileItem
            {
                Name = file.Name,
                Path = Path.GetRelativePath(_allowedRoot, file.FullName).Replace('\\', '/'),
                IsDirectory = false,
                Size = file.Length,
                LastModified = new DateTimeOffset(file.LastWriteTimeUtc).ToUnixTimeMilliseconds()
            });
        }

        return items;
    }

    public void HandleReadFile(AgentMessage message)
    {
        string? requestedPath = message.GetPayloadAsJsonSafe<ReadFileRequest>()?.Path;
        if (requestedPath == null)
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFileError, new ReadFileErrorResponse
            {
                Message = "Failed to parse the request."
            }));
            return;
        }

        string? targetPath = ResolveSafePath(requestedPath);

        if (targetPath == null)
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFileError, new ReadFileErrorResponse
            {
                Message = "Access denied: Path is outside allowed directory."
            }));
            return;
        }

        if (!File.Exists(targetPath))
        {
            _wsClient.Send(AgentMessage.CreateJson(message.MessageId, MessageType.ReadFileError, new ReadFileErrorResponse
            {
                Message = "File not found."
            }));
            return;
        }

        _ = SendFileAsync(message.MessageId, targetPath);
    }

    /// <summary>
    /// Reads the file in the background and sends its content, or an error if reading fails.
    /// </summary>
    private async Task SendFileAsync(short messageId, string targetPath)
    {
        try
        {
            // Transmit file content as raw binary bytes in the message body
            // TODO: transmitt large files in chunks if necessary
            byte[] fileBytes = await File.ReadAllBytesAsync(targetPath).ConfigureAwait(false);
            await _wsClient.SendAsync(AgentMessage.CreateBinary(messageId, MessageType.ReadFile, fileBytes)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to read file: {Path}", targetPath);
            await _wsClient.SendAsync(AgentMessage.CreateJson(messageId, MessageType.ReadFileError, new ReadFileErrorResponse
            {
                Message = ex.Message
            })).ConfigureAwait(false);
        }
    }

    private string? ResolveSafePath(string relativeOrAbsolutePath)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolutePath))
        {
            return _allowedRoot;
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
            fullPath = Path.GetFullPath(Path.Combine(_allowedRoot, normalized.TrimStart('/')));
        }

        string fullRoot = Path.GetFullPath(_allowedRoot);
        string rootWithSep = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (fullPath.Equals(fullRoot, StringComparison.OrdinalIgnoreCase) ||
            fullPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return fullPath;
        }

        return null;
    }

    private static string GetAllowedRoot(AgentConfig config, string gameDirectory)
    {
        if (!string.IsNullOrWhiteSpace(config.AllowedFileRoot) && Directory.Exists(config.AllowedFileRoot))
        {
            return Path.GetFullPath(config.AllowedFileRoot);
        }
        return Path.GetFullPath(gameDirectory);
    }
}
