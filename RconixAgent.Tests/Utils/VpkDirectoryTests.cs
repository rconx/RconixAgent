using RconixAgent.Tests.Support;
using RconixAgent.Utils;

namespace RconixAgent.Tests.Utils;

public sealed class VpkDirectoryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("RconixAgent.Tests.").FullName;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void OnlyTheVpksInTheMapsDirectoryAreMaps(int version)
    {
        string path = Path.Combine(_directory, "3625695743_dir.vpk");
        TestVpk.Write(path,
        [
            "materials/floor.vmat_c",
            "maps/de_sneid.vmap_c",
            "maps/prefabs/de_sneid_skybox.vpk",
            "maps/de_sneid.vpk",
            "maps/de_sneid_night.vpk",
            "de_root.vpk",
            "readme.txt"
        ], version);

        Assert.Equal(["de_sneid", "de_sneid_night"], VpkDirectory.ReadMapNames(path));
    }

    [Fact]
    public void ExtensionAndDirectoryAreMatchedIgnoringCase()
    {
        string path = Path.Combine(_directory, "3625695743.vpk");
        TestVpk.Write(path, ["Maps/De_Sneid.VPK"]);

        Assert.Equal(["De_Sneid"], VpkDirectory.ReadMapNames(path));
    }

    [Fact]
    public void ArchiveWithoutMapsHasNone()
    {
        string path = Path.Combine(_directory, "3625695743.vpk");
        TestVpk.Write(path, ["materials/floor.vmat_c", "maps/prefabs/skybox.vpk"]);

        Assert.Empty(VpkDirectory.ReadMapNames(path));
    }

    [Fact]
    public void PreloadDataOfTheFilesIsSkipped()
    {
        string path = Path.Combine(_directory, "3625695743_dir.vpk");
        TestVpk.Write(path, ["materials/floor.vmat_c", "maps/de_sneid.vpk", "maps/de_vine.vpk"], preloadBytes: 7);

        Assert.Equal(["de_sneid", "de_vine"], VpkDirectory.ReadMapNames(path));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0x34, 0x12 })]
    [InlineData(new byte[] { 0x01, 0x02, 0x03, 0x04, 0x02, 0, 0, 0, 0, 0, 0, 0 })]
    // Version 3
    [InlineData(new byte[] { 0x34, 0x12, 0xAA, 0x55, 0x03, 0, 0, 0, 0, 0, 0, 0 })]
    // Tree larger than the file
    [InlineData(new byte[] { 0x34, 0x12, 0xAA, 0x55, 0x01, 0, 0, 0, 0xFF, 0, 0, 0 })]
    // Tree whose string is not terminated
    [InlineData(new byte[] { 0x34, 0x12, 0xAA, 0x55, 0x01, 0, 0, 0, 0x03, 0, 0, 0, 0x76, 0x70, 0x6B })]
    // Tree whose entry is truncated
    [InlineData(new byte[] { 0x34, 0x12, 0xAA, 0x55, 0x01, 0, 0, 0, 0x08, 0, 0, 0, 0x76, 0, 0x6D, 0, 0x6E, 0, 0, 0 })]
    public void FileThatIsNotAValidVpkIsRejected(byte[] content)
    {
        string path = Path.Combine(_directory, "broken.vpk");
        File.WriteAllBytes(path, content);

        Assert.Throws<InvalidDataException>(() => VpkDirectory.ReadMapNames(path));
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);
}
