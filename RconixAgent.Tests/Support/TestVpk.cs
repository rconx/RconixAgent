using System.Text;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Writes VPK archives that list files without holding their data.
/// </summary>
internal static class TestVpk
{
    /// <summary>
    /// Writes a VPK listing the files, given as "directory/name.extension" ("name.extension" for the root).
    /// </summary>
    public static void Write(string path, IEnumerable<string> files, int version = 2, int preloadBytes = 0)
    {
        byte[] tree = Tree(files, preloadBytes);
        using BinaryWriter writer = new(File.Create(path));
        writer.Write(0x55AA1234U);
        writer.Write((uint)version);
        writer.Write((uint)tree.Length);
        if (version == 2)
        {
            writer.Write(new byte[16]);
        }

        writer.Write(tree);
    }

    /// <summary>
    /// Writes a VPK listing the maps, as maps/&lt;map&gt;.vpk, along with a file that is not a map.
    /// </summary>
    public static void WriteMaps(string path, params string[] maps) =>
        Write(path, [.. maps.Select(map => $"maps/{map}.vpk"), "maps/prefabs/skybox.vpk", "materials/floor.vmat_c"]);

    private static byte[] Tree(IEnumerable<string> files, int preloadBytes)
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);
        IEnumerable<(string Extension, string Directory, string Name)> entries = files.Select(file =>
        {
            int slash = file.LastIndexOf('/');
            string directory = slash < 0 ? " " : file[..slash];
            string fileName = file[(slash + 1)..];
            int dot = fileName.LastIndexOf('.');
            return (fileName[(dot + 1)..], directory, fileName[..dot]);
        });

        foreach (IGrouping<string, (string Extension, string Directory, string Name)> extension in entries.GroupBy(e => e.Extension))
        {
            WriteString(writer, extension.Key);
            foreach (IGrouping<string, (string Extension, string Directory, string Name)> directory in extension.GroupBy(e => e.Directory))
            {
                WriteString(writer, directory.Key);
                foreach ((string _, string _, string name) in directory)
                {
                    WriteString(writer, name);
                    writer.Write(0U); // CRC
                    writer.Write((ushort)preloadBytes);
                    writer.Write((ushort)0x7FFF); // archive index
                    writer.Write(0U); // offset
                    writer.Write(0U); // length
                    writer.Write((ushort)0xFFFF); // terminator
                    writer.Write(new byte[preloadBytes]);
                }

                WriteString(writer, "");
            }

            WriteString(writer, "");
        }

        WriteString(writer, "");
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        writer.Write(Encoding.UTF8.GetBytes(value));
        writer.Write((byte)0);
    }
}
