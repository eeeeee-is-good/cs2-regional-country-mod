using System.Text;
using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Regions.Store;
using Xunit;

namespace Regions.StoreTests;

/// <summary>The plain region folder: region.json, one file per city, signals.json. Never touches anything else.</summary>
public sealed class RegionFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "regions-folder-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private RegionFolder FromScenario(string name)
    {
        var scenario = Scenarios.Build(name).SortManifest();
        var folder = RegionFolder.Create(Path.Combine(_root, name), scenario.Manifest);
        foreach (var s in scenario.LatestSnapshots) folder.WriteCity(s);
        return folder;
    }

    [Theory]
    [InlineData("G03")]
    [InlineData("corridor")]
    public void A_saved_region_quotes_exactly_like_the_one_in_memory(string name)
    {
        var folder = FromScenario(name);
        var engine = new LandedCostEngine();
        var request = new QuoteRequest { DestCityId = Scenarios.Destination, ResourceId = Scenarios.Resource };
        var fromDisk = engine.Quote(folder.LoadState(), request);
        var inMemory = engine.Quote(Scenarios.Build(name).ToState(), request);
        Assert.Equal(RegionJson.ToBytes(inMemory), RegionJson.ToBytes(fromDisk));
    }

    [Fact]
    public void Files_are_plain_utf8_with_lf_and_no_temporary_files_are_left()
    {
        var folder = FromScenario("G03");
        foreach (var file in Directory.GetFiles(folder.Root, "*", SearchOption.AllDirectories))
        {
            Assert.EndsWith(".json", file);
            var bytes = File.ReadAllBytes(file);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, $"{file}: has a BOM");
            Assert.DoesNotContain("\r", Encoding.UTF8.GetString(bytes));
        }
        Assert.True(File.Exists(folder.CityPath("ironvale")));
        Assert.Contains("\"version\": 2", File.ReadAllText(folder.RegionPath));
    }

    [Fact]
    public void Create_never_overwrites_a_folder_with_files_in_it()
    {
        var folder = FromScenario("G01");
        var before = File.ReadAllBytes(folder.RegionPath);
        Assert.Throws<RegionFolderException>(() => RegionFolder.Create(folder.Root, Scenarios.Build("G03").Manifest));
        Assert.Equal(before, File.ReadAllBytes(folder.RegionPath));
    }

    [Fact]
    public void A_city_only_replaces_its_file_with_a_newer_snapshot()
    {
        var folder = FromScenario("G03");
        var ironvale = Scenarios.Ironvale();
        var first = ironvale.Capture();                       // seq 1: the same as on disk
        Assert.Throws<RegionFolderException>(() => folder.WriteCity(first));

        ironvale.Resource("Steel", output: 1100, inputUse: 700, capacity: 1200);
        var second = ironvale.Capture();                      // seq 2
        folder.WriteCity(second);
        Assert.Equal(1100, folder.ReadCities().Single(c => c.CityId == "ironvale").Resources[0].RealizedOutputPerGameDay);

        Assert.Throws<RegionFolderException>(() => folder.WriteCity(first)); // an older save never wins
    }

    [Fact]
    public void Cities_outside_the_region_are_refused()
    {
        var folder = FromScenario("G01");
        Assert.Throws<RegionFolderException>(() => folder.WriteCity(new SyntheticCity("nowhere").Capture()));
    }

    [Fact]
    public void Broken_or_mismatched_files_are_reported_with_their_path()
    {
        var folder = FromScenario("G01");
        File.WriteAllText(folder.CityPath("carford"), "{ not json");
        var ex = Assert.Throws<RegionFolderException>(() => folder.ReadCities());
        Assert.Contains("carford.json", ex.Message);

        folder = FromScenario("G03");
        File.Copy(folder.CityPath("ironvale"), folder.CityPath("carford"), overwrite: true);
        Assert.Contains("file name", Assert.Throws<RegionFolderException>(() => folder.ReadCities()).Message);

        Assert.Throws<RegionFolderException>(() => RegionFolder.Open(Path.Combine(_root, "missing")));
    }

    [Fact]
    public void Periods_move_applied_prices_and_freeze_inactive_cities()
    {
        var folder = FromScenario("G03");
        Assert.Null(folder.ReadSignals());
        var first = folder.AdvancePeriod();
        Assert.Equal(1, first.Period);

        var reopened = RegionFolder.Open(folder.Root);
        var second = reopened.AdvancePeriod(active: new HashSet<string> { "ironvale" });
        Assert.Equal(2, second.Period);
        Assert.Equal(SignalStatus.Frozen, second.Signals.Single(s => s.CityId == "carford" && s.ResourceId == "Steel").Buy.Status);
        Assert.Equal(RegionJson.ToBytes(second), File.ReadAllBytes(reopened.SignalsPath));
    }
}

/// <summary>Step 3: a play session runs on the real region folder exactly as it does in memory.</summary>
public sealed class RegionFolderSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "regions-session-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static List<DayRecord> Script(PlaySession play)
    {
        var days = new List<DayRecord>();
        play.Load("ironvale"); days.AddRange(play.Play(8));
        play.Apply(new RegionChange { Good = "Steel", WorldPricePercent = 30, CityId = "midway", UsePercent = 20 });
        play.Switch("carford"); days.AddRange(play.Play(8));
        play.Close();
        play.Load("midway"); days.AddRange(play.Play(4));
        return days;
    }

    [Fact]
    public void The_same_session_gives_the_same_days_on_disk_and_in_memory()
    {
        PlaySession Begin(IRegionStorage storage)
        {
            var s = Scenarios.Build("corridor");
            s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
            return PlaySession.Start(storage, new GameSaves(), s.Manifest, s.LatestSnapshots);
        }

        var folder = RegionFolder.Create(_root, new RegionManifest());
        var onDisk = Script(Begin(folder));
        var inMemory = Script(Begin(new MemoryRegionStorage()));
        Assert.Equal(RegionJson.ToBytes(inMemory), RegionJson.ToBytes(onDisk));

        // What is on disk: the clock, an estimate per city, the published figures and the applied prices.
        var reopened = RegionFolder.Open(_root);
        Assert.Equal(("midway", 20), (reopened.ReadClock().Loaded, reopened.ReadClock().Day));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(_root, "estimates")).Length);
        Assert.Equal(2, reopened.ReadCities().Single(c => c.CityId == "ironvale").Seq);
        Assert.Equal(20, reopened.ReadSignals()!.Period);
        Assert.Equal(reopened.ReadEstimate("carford")!.Output("Steel"), RegionJson.FromBytes<CityModel>(File.ReadAllBytes(reopened.EstimatePath("carford"))).Output("Steel"));
    }
}
