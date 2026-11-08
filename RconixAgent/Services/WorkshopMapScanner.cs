using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RconixAgent.Protocol.Models;
using RconixAgent.Utils;

namespace RconixAgent.Services;

/// <summary>
/// Finds the workshop maps in the content directory of the Steam workshop, where the dedicated server downloads each
/// item into game/bin/&lt;platform&gt;/steamapps/workshop/content/730/&lt;workshop ID&gt;/, as a VPK named after the
/// item (single or split into chunks) along with a publish_data.txt that describes it. The VPK holds each map as
/// maps/&lt;map&gt;.vpk, named as the game reports it, which the title need not match.
/// </summary>
public sealed class WorkshopMapScanner(string gameDirectory)
{
    private const string CounterStrikeAppId = "730";
    private const string PublishDataFile = "publish_data.txt";
    private static readonly string[] Platforms = ["linuxsteamrt64", "win64"];

    // The map names read from each VPK, until the file changes; VPKs are large and seldom change.
    private readonly ConcurrentDictionary<string, CachedMapNames> _mapNamesCache = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the downloaded workshop maps, ordered by workshop ID; throws on I/O failures.
    /// </summary>
    public IReadOnlyList<WorkshopMapInfo> Scan()
    {
        SortedDictionary<ulong, WorkshopMapInfo> maps = [];
        HashSet<string> scannedVpks = new(StringComparer.Ordinal);
        foreach (string contentDirectory in ContentDirectories())
        {
            foreach (string itemDirectory in Directory.EnumerateDirectories(contentDirectory))
            {
                if (ulong.TryParse(Path.GetFileName(itemDirectory), out ulong id) && id != 0 && !maps.ContainsKey(id)
                    && Directory.EnumerateFiles(itemDirectory, "*.vpk").Any())
                {
                    maps[id] = ReadMap(id, itemDirectory, scannedVpks);
                }
            }
        }

        // Forget the VPKs that have been removed.
        foreach (string path in _mapNamesCache.Keys.Where(path => !scannedVpks.Contains(path)))
        {
            _mapNamesCache.TryRemove(path, out _);
        }

        return maps.Values.ToList();
    }

    private IEnumerable<string> ContentDirectories() =>
        Platforms
            .Select(platform => Path.Combine(gameDirectory, "bin", platform, "steamapps", "workshop", "content", CounterStrikeAppId))
            .Where(Directory.Exists);

    /// <summary>
    /// Describes the workshop item from its VPK and its publish_data.txt, leaving the title out without it.
    /// </summary>
    private WorkshopMapInfo ReadMap(ulong id, string itemDirectory, HashSet<string> scannedVpks)
    {
        string publishDataPath = Path.Combine(itemDirectory, PublishDataFile);
        Dictionary<string, string> publishData = File.Exists(publishDataPath)
            ? ParseKeyValues(File.ReadAllText(publishDataPath))
            : [];

        return new WorkshopMapInfo
        {
            WorkshopId = id,
            Title = NonBlank(publishData.GetValueOrDefault("title")),
            Maps = ReadMapNames(itemDirectory, scannedVpks)
        };
    }

    /// <summary>
    /// Returns the names of the maps in the VPKs of the item: the &lt;map&gt;_dir.vpk of each VPK split into chunks
    /// (&lt;map&gt;_000.vpk, &lt;map&gt;_001.vpk...), or else each single-file VPK.
    /// </summary>
    private List<string> ReadMapNames(string itemDirectory, HashSet<string> scannedVpks)
    {
        List<string> vpks = Directory.EnumerateFiles(itemDirectory, "*.vpk")
            .Where(path => !IsChunk(Path.GetFileNameWithoutExtension(path)))
            .Order(StringComparer.Ordinal)
            .ToList();
        scannedVpks.UnionWith(vpks);

        return vpks
            .SelectMany(GetMapNames)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private IReadOnlyList<string> GetMapNames(string vpkPath)
    {
        FileInfo file = new(vpkPath);
        if (_mapNamesCache.TryGetValue(vpkPath, out CachedMapNames? cached)
            && cached.LastWriteTimeUtc == file.LastWriteTimeUtc && cached.Length == file.Length)
        {
            return cached.MapNames;
        }

        IReadOnlyList<string> mapNames;
        try
        {
            mapNames = VpkDirectory.ReadMapNames(vpkPath);
        }
        catch (InvalidDataException)
        {
            // Not a VPK of a map, e.g. one still being downloaded.
            mapNames = [];
        }

        _mapNamesCache[vpkPath] = new CachedMapNames(file.LastWriteTimeUtc, file.Length, mapNames);
        return mapNames;
    }

    /// <summary>
    /// Whether the file name is a chunk of a split VPK, which ends with an underscore and three digits; the chunks
    /// hold the data, while the &lt;name&gt;_dir.vpk holds the file list.
    /// </summary>
    private static bool IsChunk(string name) =>
        name.Length > 4 && name[^4] == '_' && name[^3..].All(char.IsAsciiDigit);

    private sealed record CachedMapNames(DateTime LastWriteTimeUtc, long Length, IReadOnlyList<string> MapNames);

    private static string? NonBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// Returns the key-value pairs directly inside the root block of a Valve KeyValues text, such as
    /// "publish_data" { "title" "Raid" "source_folder" "mp_raid" }. Nested blocks are skipped; keys are case-insensitive.
    /// </summary>
    internal static Dictionary<string, string> ParseKeyValues(string text)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        List<Token> tokens = Tokenize(text);
        int depth = 0;
        int i = 0;
        while (i < tokens.Count)
        {
            Token token = tokens[i];
            if (token.Kind == TokenKind.OpenBrace)
            {
                depth++;
            }
            else if (token.Kind == TokenKind.CloseBrace)
            {
                depth--;
            }
            else if (depth == 1 && i + 1 < tokens.Count && tokens[i + 1].Kind == TokenKind.String)
            {
                values.TryAdd(token.Value, tokens[i + 1].Value);
                i++;
            }

            i++;
        }

        return values;
    }

    private static List<Token> Tokenize(string text)
    {
        List<Token> tokens = [];
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                int lineEnd = text.IndexOf('\n', i);
                i = lineEnd < 0 ? text.Length : lineEnd + 1;
            }
            else if (c is '{' or '}')
            {
                tokens.Add(new Token(c == '{' ? TokenKind.OpenBrace : TokenKind.CloseBrace, string.Empty));
                i++;
            }
            else if (c == '"')
            {
                i = ReadQuoted(text, i + 1, out string value);
                tokens.Add(new Token(TokenKind.String, value));
            }
            else
            {
                int start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('"' or '{' or '}'))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.String, text[start..i]));
            }
        }

        return tokens;
    }

    /// <summary>
    /// Reads a quoted string from just after its opening quote, unescaping \", \\, \n and \t, and returns the
    /// position after its closing quote.
    /// </summary>
    private static int ReadQuoted(string text, int i, out string value)
    {
        StringBuilder builder = new();
        while (i < text.Length && text[i] != '"')
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                builder.Append(text[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    char escaped => escaped
                });
            }
            else
            {
                builder.Append(text[i]);
            }

            i++;
        }

        value = builder.ToString();
        return i + 1;
    }

    private enum TokenKind
    {
        String,
        OpenBrace,
        CloseBrace
    }

    private readonly record struct Token(TokenKind Kind, string Value);
}
