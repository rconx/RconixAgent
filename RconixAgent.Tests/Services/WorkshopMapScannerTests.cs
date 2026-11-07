using System.Globalization;
using RconixAgent.Services;

namespace RconixAgent.Tests.Services;

public sealed class WorkshopMapScannerTests : IDisposable
{
    // As downloaded by a CS2 dedicated server.
    private const string RaidPublishData =
        "\"publish_data\"\n{\n\t\"title\"\t\t\"Raid - Black Ops II\"\n\t\"source_folder\"\t\t\"mp_raid\"\n" +
        "\t\"publish_time\"\t\t\"1699778689\"\n\t\"publish_time_readable\"\t\t\"11/12/2023 01:44:49 AM\"\n}\n";

    private readonly string _gameDirectory = Directory.CreateTempSubdirectory("RconixAgent.Tests.").FullName;

    [Fact]
    public void NothingIsFoundWithoutTheWorkshopDirectory()
    {
        Assert.Empty(Scan());
    }

    [Fact]
    public void MapIsDescribedByItsPublishData()
    {
        AddWorkshopMap(3070346180, RaidPublishData);

        Assert.Equal([(3070346180UL, "Raid - Black Ops II", "mp_raid")], Scan());
    }

    [Fact]
    public void DownloadedMapsAreListedInWorkshopIdOrder()
    {
        AddWorkshopMap(3104677425, PublishData("Redline", "aim_redline"));
        AddWorkshopMap(3070346180, RaidPublishData);

        Assert.Equal([(3070346180UL, "Raid - Black Ops II", "mp_raid"), (3104677425UL, "Redline", "aim_redline")], Scan());
    }

    [Fact]
    public void MapWithoutPublishDataIsListedWithoutItsTitleAndSourceFolder()
    {
        AddWorkshopMap(3070346180, publishData: null);

        Assert.Equal([(3070346180UL, (string?)null, (string?)null)], Scan());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not key values")]
    [InlineData("\"publish_data\"\n{\n\t\"title\"\t\"  \"\n}\n")]
    [InlineData("\"publish_data\"\n{\n\t\"publish_time\"\t\"1699778689\"\n}\n")]
    public void MissingOrBlankPublishDataValuesAreLeftOut(string publishData)
    {
        AddWorkshopMap(3070346180, publishData);

        Assert.Equal([(3070346180UL, (string?)null, (string?)null)], Scan());
    }

    [Fact]
    public void ItemsWithoutAVpkAndNonWorkshopDirectoriesAreNotListed()
    {
        AddWorkshopMap(3070346180, RaidPublishData);
        string itemWithoutVpk = Path.Combine(ContentDirectory("linuxsteamrt64"), "3104677425");
        Directory.CreateDirectory(itemWithoutVpk);
        File.WriteAllText(Path.Combine(itemWithoutVpk, "publish_data.txt"), PublishData("Redline", "aim_redline"));
        Directory.CreateDirectory(Path.Combine(ContentDirectory("linuxsteamrt64"), "temp"));

        Assert.Equal([(3070346180UL, "Raid - Black Ops II", "mp_raid")], Scan());
    }

    [Fact]
    public void WindowsServerWorkshopDirectoryIsScanned()
    {
        AddWorkshopMap(3070346180, RaidPublishData, platform: "win64");

        Assert.Equal([(3070346180UL, "Raid - Black Ops II", "mp_raid")], Scan());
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

    private List<(ulong, string?, string?)> Scan() =>
        new WorkshopMapScanner(_gameDirectory).Scan().Select(map => (map.WorkshopId, map.Title, map.SourceFolder)).ToList();

    private static string PublishData(string title, string sourceFolder) =>
        $"\"publish_data\"\n{{\n\t\"title\"\t\t\"{title}\"\n\t\"source_folder\"\t\t\"{sourceFolder}\"\n}}\n";

    private void AddWorkshopMap(ulong id, string? publishData, string platform = "linuxsteamrt64")
    {
        string name = id.ToString(CultureInfo.InvariantCulture);
        string itemDirectory = Path.Combine(ContentDirectory(platform), name);
        Directory.CreateDirectory(itemDirectory);
        File.WriteAllText(Path.Combine(itemDirectory, name + ".vpk"), "");
        if (publishData != null)
        {
            File.WriteAllText(Path.Combine(itemDirectory, "publish_data.txt"), publishData);
        }
    }

    private string ContentDirectory(string platform) =>
        Path.Combine(_gameDirectory, "bin", platform, "steamapps", "workshop", "content", "730");

    public void Dispose() => Directory.Delete(_gameDirectory, recursive: true);
}
