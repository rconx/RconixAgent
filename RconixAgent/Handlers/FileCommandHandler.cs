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
    private readonly string _gameDirectory;

    public FileCommandHandler(BasePlugin plugin, AgentConfig config, string gameDirectory)
    {
        _plugin = plugin;
        _config = config;
        _gameDirectory = gameDirectory;
    }

    public Task<AgentMessage?> ListFilesAsync(AgentMessage message) => HandleSafelyAsync(message, HandleListFilesAsync);

    public Task<AgentMessage?> ReadFileAsync(AgentMessage message) => HandleSafelyAsync(message, HandleReadFileAsync);

    private async Task<AgentMessage?> HandleSafelyAsync(AgentMessage message, Func<AgentMessage, Task<AgentMessage?>> handle)
    {
        try
        {
            return await handle(message).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Error while processing {Type} message ID {MessageId}", message.Type, message.MessageId);
            return null;
        }
    }

    private Task<AgentMessage?> HandleListFilesAsync(AgentMessage message)
    {
        string requestedPath = string.Empty;
        bool recursive = false;

        try
        {
            var req = message.GetPayloadAsJson<ListFilesRequest>();
            if (req != null)
            {
                requestedPath = req.Path ?? string.Empty;
                recursive = req.Recursive;
            }
            else
            {
                requestedPath = message.GetPayloadAsString();
            }
        }
        catch
        {
            requestedPath = message.GetPayloadAsString();
        }

        string root = GetAllowedRoot();
        string? targetPath = ResolveSafePath(root, requestedPath);

        if (targetPath == null)
        {
            return Task.FromResult<AgentMessage?>(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Path = requestedPath,
                Error = "Access denied: Path is outside allowed directory."
            }));
        }

        if (!Directory.Exists(targetPath))
        {
            return Task.FromResult<AgentMessage?>(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Path = requestedPath,
                Error = "Directory not found."
            }));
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
                    LastModified = dir.LastWriteTimeUtc.ToString("o")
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
                    LastModified = file.LastWriteTimeUtc.ToString("o")
                });
            }

            return Task.FromResult<AgentMessage?>(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = true,
                Path = Path.GetRelativePath(root, targetPath).Replace('\\', '/'),
                Files = items
            }));
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to list files in: {Path}", targetPath);
            return Task.FromResult<AgentMessage?>(AgentMessage.CreateJson(message.MessageId, MessageType.ListFiles, new ListFilesResponse
            {
                Success = false,
                Path = requestedPath,
                Error = ex.Message
            }));
        }
    }

    private async Task<AgentMessage?> HandleReadFileAsync(AgentMessage message)
    {
        string requestedPath = string.Empty;

        try
        {
            var req = message.GetPayloadAsJson<ReadFileRequest>();
            if (req != null && !string.IsNullOrWhiteSpace(req.Path))
            {
                requestedPath = req.Path;
            }
            else
            {
                requestedPath = message.GetPayloadAsString();
            }
        }
        catch
        {
            requestedPath = message.GetPayloadAsString();
        }

        string root = GetAllowedRoot();
        string? targetPath = ResolveSafePath(root, requestedPath);

        if (targetPath == null)
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Path = requestedPath,
                Error = "Access denied: Path is outside allowed directory."
            });
        }

        if (!File.Exists(targetPath))
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Path = requestedPath,
                Error = "File not found."
            });
        }

        try
        {
            // Transmit file content as raw binary bytes in the message body
            byte[] fileBytes = await File.ReadAllBytesAsync(targetPath).ConfigureAwait(false);
            return AgentMessage.CreateBinary(message.MessageId, MessageType.ReadFile, fileBytes);
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to read file: {Path}", targetPath);
            return AgentMessage.CreateJson(message.MessageId, MessageType.ReadFile, new ReadFileResponse
            {
                Success = false,
                Path = requestedPath,
                Error = ex.Message
            });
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
