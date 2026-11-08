using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace RconixAgent.Utils;

/// <summary>
/// Reads the file list of a Valve VPK archive (version 1 or 2): either a single-file VPK or the &lt;name&gt;_dir.vpk of
/// a VPK split into chunks. Only the header and the directory tree at the start of the file are read.
/// </summary>
public static class VpkDirectory
{
    private const uint Signature = 0x55AA1234;
    private const int HeaderSizeV1 = 12;
    private const int HeaderSizeV2 = 28;
    // CRC (4), preload bytes (2), archive index (2), offset (4), length (4), terminator (2)
    private const int EntrySize = 18;
    private const int PreloadBytesOffset = 4;
    private const int MaxTreeSize = 64 * 1024 * 1024;

    /// <summary>
    /// Returns the names of the maps in the archive, stored as maps/&lt;map&gt;.vpk; throws
    /// <see cref="InvalidDataException"/> if it is not a VPK.
    /// </summary>
    public static IReadOnlyList<string> ReadMapNames(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        Span<byte> header = stackalloc byte[HeaderSizeV1];
        if (stream.Length < HeaderSizeV1)
        {
            throw new InvalidDataException($"{path} is not a VPK archive");
        }

        stream.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32LittleEndian(header) != Signature)
        {
            throw new InvalidDataException($"{path} is not a VPK archive");
        }

        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        uint treeSize = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        int headerSize = version switch
        {
            1 => HeaderSizeV1,
            2 => HeaderSizeV2,
            _ => throw new InvalidDataException($"{path} has an unsupported VPK version {version}")
        };
        if (treeSize > MaxTreeSize || headerSize + treeSize > stream.Length)
        {
            throw new InvalidDataException($"{path} has an invalid VPK directory tree size");
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent((int)treeSize);
        try
        {
            stream.Position = headerSize;
            stream.ReadExactly(buffer, 0, (int)treeSize);
            return ParseMapNames(buffer.AsSpan(0, (int)treeSize));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Walks the tree, which lists extensions, then directories, then file names, each level ended by an empty
    /// string; every file name is followed by its entry and preload data. Only the names under the vpk extension and
    /// the maps directory are decoded, and the walk stops once they have been read, as each appears once.
    /// </summary>
    private static List<string> ParseMapNames(ReadOnlySpan<byte> tree)
    {
        List<string> maps = [];
        int position = 0;
        while (ReadString(tree, ref position) is { Length: > 0 } extension)
        {
            bool isVpk = Ascii.EqualsIgnoreCase(extension, "vpk"u8);
            while (ReadString(tree, ref position) is { Length: > 0 } directory)
            {
                bool isMaps = isVpk && Ascii.EqualsIgnoreCase(directory, "maps"u8);
                while (ReadString(tree, ref position) is { Length: > 0 } name)
                {
                    if (isMaps)
                    {
                        maps.Add(Encoding.UTF8.GetString(name));
                    }

                    SkipEntry(tree, ref position);
                }

                if (isMaps)
                {
                    return maps;
                }
            }

            if (isVpk)
            {
                return maps;
            }
        }

        return maps;
    }

    private static void SkipEntry(ReadOnlySpan<byte> tree, ref int position)
    {
        if (position + EntrySize > tree.Length)
        {
            throw new InvalidDataException("The VPK directory tree is truncated");
        }

        int preloadBytes = BinaryPrimitives.ReadUInt16LittleEndian(tree[(position + PreloadBytesOffset)..]);
        position += EntrySize + preloadBytes;
    }

    /// <summary>
    /// Returns the null-terminated string at the position, without decoding it, and moves past it.
    /// </summary>
    private static ReadOnlySpan<byte> ReadString(ReadOnlySpan<byte> tree, ref int position)
    {
        int length = position < tree.Length ? tree[position..].IndexOf((byte)0) : -1;
        if (length < 0)
        {
            throw new InvalidDataException("The VPK directory tree is truncated");
        }

        ReadOnlySpan<byte> value = tree.Slice(position, length);
        position += length + 1;
        return value;
    }
}
