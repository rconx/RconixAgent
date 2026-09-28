using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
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
/// Handles UNLOAD_PLUGIN, RELOAD_PLUGIN, and LOAD_PLUGIN (with binary/base64 payload).
/// </summary>
public sealed class PluginCommandHandler
{
    private readonly BasePlugin _plugin;
    private readonly StatsCollector _statsCollector;

    public PluginCommandHandler(BasePlugin plugin, StatsCollector statsCollector)
    {
        _plugin = plugin;
        _statsCollector = statsCollector;
    }

    public Task<AgentMessage?> UnloadPluginAsync(AgentMessage message) => HandleSafelyAsync(message, HandleUnloadPluginAsync);

    public Task<AgentMessage?> ReloadPluginAsync(AgentMessage message) => HandleSafelyAsync(message, HandleReloadPluginAsync);

    public Task<AgentMessage?> LoadPluginAsync(AgentMessage message) => HandleSafelyAsync(message, HandleLoadPluginAsync);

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

    private async Task<AgentMessage?> HandleUnloadPluginAsync(AgentMessage message)
    {
        string pluginName = ExtractPluginName(message);

        if (string.IsNullOrWhiteSpace(pluginName))
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.UnloadPlugin, new PluginActionResponse
            {
                Success = false,
                PluginName = string.Empty,
                Action = "unload",
                Error = "Plugin name cannot be empty."
            });
        }

        _plugin.Logger.LogInformation("Unloading plugin: {PluginName}", pluginName);

        var tcs = new TaskCompletionSource<PluginActionResponse>();

        Server.NextFrame(() =>
        {
            try
            {
                Server.ExecuteCommand($"css_plugins unload \"{pluginName}\"");
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = true,
                    PluginName = pluginName,
                    Action = "unload",
                    Message = $"Executed unload command for plugin '{pluginName}'."
                });
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogError(ex, "Failed to unload plugin: {PluginName}", pluginName);
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = false,
                    PluginName = pluginName,
                    Action = "unload",
                    Error = ex.Message
                });
            }
        });

        var res = await tcs.Task.ConfigureAwait(false);
        return AgentMessage.CreateJson(message.MessageId, MessageType.UnloadPlugin, res);
    }

    private async Task<AgentMessage?> HandleReloadPluginAsync(AgentMessage message)
    {
        string pluginName = ExtractPluginName(message);

        if (string.IsNullOrWhiteSpace(pluginName))
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.ReloadPlugin, new PluginActionResponse
            {
                Success = false,
                PluginName = string.Empty,
                Action = "reload",
                Error = "Plugin name cannot be empty."
            });
        }

        _plugin.Logger.LogInformation("Reloading plugin: {PluginName}", pluginName);

        var tcs = new TaskCompletionSource<PluginActionResponse>();

        Server.NextFrame(() =>
        {
            try
            {
                Server.ExecuteCommand($"css_plugins reload \"{pluginName}\"");
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = true,
                    PluginName = pluginName,
                    Action = "reload",
                    Message = $"Executed reload command for plugin '{pluginName}'."
                });
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogError(ex, "Failed to reload plugin: {PluginName}", pluginName);
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = false,
                    PluginName = pluginName,
                    Action = "reload",
                    Error = ex.Message
                });
            }
        });

        var res = await tcs.Task.ConfigureAwait(false);
        return AgentMessage.CreateJson(message.MessageId, MessageType.ReloadPlugin, res);
    }

    private async Task<AgentMessage?> HandleLoadPluginAsync(AgentMessage message)
    {
        string pluginName = string.Empty;
        string fileName = string.Empty;
        byte[]? pluginBytes = null;

        // Try parsing JSON format first
        if (message.Payload.Length > 0 && message.Payload[0] == (byte)'{')
        {
            try
            {
                var req = message.GetPayloadAsJson<LoadPluginRequest>();
                if (req != null && !string.IsNullOrWhiteSpace(req.PluginName))
                {
                    pluginName = req.PluginName.Trim();
                    fileName = string.IsNullOrWhiteSpace(req.FileName) ? $"{pluginName}.dll" : req.FileName.Trim();
                    if (!string.IsNullOrWhiteSpace(req.ContentBase64))
                    {
                        pluginBytes = Convert.FromBase64String(req.ContentBase64);
                    }
                }
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogWarning(ex, "Failed to parse JSON for LOAD_PLUGIN");
            }
        }

        // If not JSON or no bytes, try binary parsing:
        // [2 bytes plugin name length][UTF-8 name][raw bytes]
        if (pluginBytes == null && message.Payload.Length > 2)
        {
            try
            {
                ushort nameLen = BinaryPrimitives.ReadUInt16BigEndian(message.Payload.AsSpan(0, 2));
                if (message.Payload.Length >= 2 + nameLen)
                {
                    pluginName = Encoding.UTF8.GetString(message.Payload, 2, nameLen).Trim();
                    fileName = $"{pluginName}.dll";
                    int dataOffset = 2 + nameLen;
                    int dataLength = message.Payload.Length - dataOffset;
                    pluginBytes = new byte[dataLength];
                    Buffer.BlockCopy(message.Payload, dataOffset, pluginBytes, 0, dataLength);
                }
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogWarning(ex, "Failed to parse binary format for LOAD_PLUGIN");
            }
        }

        if (string.IsNullOrWhiteSpace(pluginName) || pluginBytes == null || pluginBytes.Length == 0)
        {
            return AgentMessage.CreateJson(message.MessageId, MessageType.LoadPlugin, new PluginActionResponse
            {
                Success = false,
                PluginName = pluginName,
                Action = "load",
                Error = "Invalid LOAD_PLUGIN request: plugin name or binary content was missing."
            });
        }

        // Sanitize pluginName
        pluginName = Path.GetFileName(pluginName);
        fileName = Path.GetFileName(fileName);

        string pluginsDir = _statsCollector.GetPluginsDirectory();
        string targetDir = Path.Combine(pluginsDir, pluginName);
        string targetFile = Path.Combine(targetDir, fileName);

        _plugin.Logger.LogInformation("Saving new plugin '{PluginName}' to: {Path} ({Bytes} bytes)", pluginName, targetFile, pluginBytes.Length);

        try
        {
            Directory.CreateDirectory(targetDir);
            await File.WriteAllBytesAsync(targetFile, pluginBytes).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _plugin.Logger.LogError(ex, "Failed to write plugin DLL to disk: {Path}", targetFile);
            return AgentMessage.CreateJson(message.MessageId, MessageType.LoadPlugin, new PluginActionResponse
            {
                Success = false,
                PluginName = pluginName,
                Action = "load",
                Error = $"Failed to write file to disk: {ex.Message}"
            });
        }

        // Dispatch load command to main game thread
        var tcs = new TaskCompletionSource<PluginActionResponse>();

        Server.NextFrame(() =>
        {
            try
            {
                Server.ExecuteCommand($"css_plugins load \"{pluginName}\"");
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = true,
                    PluginName = pluginName,
                    Action = "load",
                    Message = $"Plugin '{pluginName}' saved successfully and load command executed."
                });
            }
            catch (Exception ex)
            {
                _plugin.Logger.LogError(ex, "Failed to execute load command for plugin: {PluginName}", pluginName);
                tcs.TrySetResult(new PluginActionResponse
                {
                    Success = false,
                    PluginName = pluginName,
                    Action = "load",
                    Error = ex.Message
                });
            }
        });

        var res = await tcs.Task.ConfigureAwait(false);
        return AgentMessage.CreateJson(message.MessageId, MessageType.LoadPlugin, res);
    }

    private static string ExtractPluginName(AgentMessage message)
    {
        try
        {
            var req = message.GetPayloadAsJson<PluginActionRequest>();
            if (req != null && !string.IsNullOrWhiteSpace(req.PluginName))
            {
                return req.PluginName.Trim();
            }
        }
        catch
        {
            // Ignore
        }

        return message.GetPayloadAsString().Trim().Trim('"', '\'');
    }
}
