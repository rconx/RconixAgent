using System.Globalization;
using RconixAgent.Protocol.Models;
using RconixAgent.Services;
using RconixAgent.Tests.Support;

namespace RconixAgent.Tests.Services;

public sealed class WorkshopMapScannerTests : IDisposable
{
    // As downloaded by a CS2 dedicated server.
    private const string RaidPublishData =
        "\"publish_data\"\n{\n\t\"title\"\t\t\"Raid - Black Ops II\"\n\t\"source_folder\"\t\t\"mp_raid\"\n" +
        "\t\"publish_time\"\t\t\"1699778689\"\n\t\"publish_time_readable\"\t\t\"11/12/2023 01:44:49 AM\"\n}\n";

    private readonly string _gameDirectory = Directory.CreateTempSubdirectory("RconixAgent.Tests.").FullName;
    private readonly WorkshopMapScanner _scanner;

    public WorkshopMapScannerTests()
    {
        _scanner = new WorkshopMapScanner(_gameDirectory);
    }

    [Fact]
    public void NothingIsFoundWithoutTheWorkshopDirectory()
    {
        Assert.Empty(Scan());
    }

    [Fact]
    public void MapIsDescribedByItsPublishData()
    {
        AddWorkshopMap(3070346180, RaidPublishData);

        Assert.Equal([(3070346180UL, "Raid - Black Ops II")], Scan());
    }

    [Fact]
    public void DownloadedMapsAreListedInWorkshopIdOrder()
    {
        AddWorkshopMap(3104677425, PublishData("Redline", "aim_redline"));
        AddWorkshopMap(3070346180, RaidPublishData);

        Assert.Equal([(3070346180UL, "Raid - Black Ops II"), (3104677425UL, "Redline")], Scan());
    }

    [Fact]
    public void MapWithoutPublishDataIsListedWithoutItsTitle()
    {
        AddWorkshopMap(3070346180, publishData: null);

        Assert.Equal([(3070346180UL, (string?)null)], Scan());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not key values")]
    [InlineData("\"publish_data\"\n{\n\t\"title\"\t\"  \"\n}\n")]
    [InlineData("\"publish_data\"\n{\n\t\"publish_time\"\t\"1699778689\"\n}\n")]
    public void MissingOrBlankPublishDataValuesAreLeftOut(string publishData)
    {
        AddWorkshopMap(3070346180, publishData);

        Assert.Equal([(3070346180UL, (string?)null)], Scan());
    }

    [Fact]
    public void ItemsWithoutAVpkAndNonWorkshopDirectoriesAreNotListed()
    {
        AddWorkshopMap(3070346180, RaidPublishData);
        string itemWithoutVpk = Path.Combine(ContentDirectory("linuxsteamrt64"), "3104677425");
        Directory.CreateDirectory(itemWithoutVpk);
        File.WriteAllText(Path.Combine(itemWithoutVpk, "publish_data.txt"), PublishData("Redline", "aim_redline"));
        Directory.CreateDirectory(Path.Combine(ContentDirectory("linuxsteamrt64"), "temp"));

        Assert.Equal([(3070346180UL, "Raid - Black Ops II")], Scan());
    }

    [Fact]
    public void WindowsServerWorkshopDirectoryIsScanned()
    {
        AddWorkshopMap(3070346180, RaidPublishData, platform: "win64");

        Assert.Equal([(3070346180UL, "Raid - Black Ops II")], Scan());
    }

    [Fact]
    public void MapsAreNamedAfterTheMapsInTheVpkRatherThanThePublishData()
    {
        string item = AddWorkshopMap(3625695743, PublishData("de_sneid", "eids"), vpk: false);
        TestVpk.WriteMaps(Path.Combine(item, "3625695743.vpk"), "de_sneid");

        WorkshopMapInfo map = Assert.Single(_scanner.Scan());

        Assert.Equal("de_sneid", map.Title);
        Assert.Equal(["de_sneid"], map.Maps);
    }

    [Fact]
    public void MapsOfAVpkSplitIntoChunksAreReadFromItsDirectory()
    {
        string item = AddWorkshopMap(3777797034, PublishData("Vine", "de_vine"), vpk: false);
        TestVpk.WriteMaps(Path.Combine(item, "3777797034_dir.vpk"), "de_vine_night", "de_vine");
        File.WriteAllText(Path.Combine(item, "3777797034_000.vpk"), "map data");
        File.WriteAllText(Path.Combine(item, "3777797034_001.vpk"), "map data");

        Assert.Equal(["de_vine", "de_vine_night"], Assert.Single(_scanner.Scan()).Maps);
    }

    [Fact]
    public void VpkThatCannotBeReadHasNoMaps()
    {
        AddWorkshopMap(3070346180, RaidPublishData);

        Assert.Empty(Assert.Single(_scanner.Scan()).Maps);
    }

    [Fact]
    public void MapsAreReadAgainOnceTheVpkChanges()
    {
        string vpk = Path.Combine(AddWorkshopMap(3625695743, publishData: null, vpk: false), "3625695743.vpk");
        TestVpk.WriteMaps(vpk, "de_sneid");
        Assert.Equal(["de_sneid"], Assert.Single(_scanner.Scan()).Maps);

        TestVpk.WriteMaps(vpk, "de_sneid", "de_sneid_night");
        File.SetLastWriteTimeUtc(vpk, DateTime.UtcNow.AddMinutes(1));

        Assert.Equal(["de_sneid", "de_sneid_night"], Assert.Single(_scanner.Scan()).Maps);
    }

    [Fact]
    public void KeyValuesAreReadOnlyFromTheRootBlock()
    {
        Dictionary<string, string> values = WorkshopMapScanner.ParseKeyValues(
            "// comment\n\"publish_data\"\n{\n\t\"Title\" \"Say \\\"hi\\\" \\\\ there\" // trailing\n" +
            "\t\"nested\"\n\t{\n\t\t\"source_folder\" \"inner\"\n\t}\n\tsource_folder mp_raid\n}\n");

        Assert.Equal("Say \"hi\" \\ there", values["title"]);
        Assert.Equal("mp_raid", values["source_folder"]);
        Assert.Equal(2, values.Count);
    }

    private List<(ulong, string?)> Scan() =>
        _scanner.Scan().Select(map => (map.WorkshopId, map.Title)).ToList();

    private static string PublishData(string title, string sourceFolder) =>
        $"\"publish_data\"\n{{\n\t\"title\"\t\t\"{title}\"\n\t\"source_folder\"\t\t\"{sourceFolder}\"\n}}\n";

    /// <summary>
    /// Adds a workshop item, with an empty VPK unless told otherwise, and returns its directory.
    /// </summary>
    private string AddWorkshopMap(ulong id, string? publishData, string platform = "linuxsteamrt64", bool vpk = true)
    {
        string name = id.ToString(CultureInfo.InvariantCulture);
        string itemDirectory = Path.Combine(ContentDirectory(platform), name);
        Directory.CreateDirectory(itemDirectory);
        if (vpk)
        {
            File.WriteAllText(Path.Combine(itemDirectory, name + ".vpk"), "");
        }

        if (publishData != null)
        {
            File.WriteAllText(Path.Combine(itemDirectory, "publish_data.txt"), publishData);
        }

        return itemDirectory;
    }

    private string ContentDirectory(string platform) =>
        Path.Combine(_gameDirectory, "bin", platform, "steamapps", "workshop", "content", "730");

    public void Dispose() => Directory.Delete(_gameDirectory, recursive: true);
}
