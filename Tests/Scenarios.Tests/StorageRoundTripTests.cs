using System.Text;
using System.Text.Json.Nodes;
using Regions.Contracts;
using Regions.Simulator;
using Regions.Store;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: the mod's files (RegionMod's IRegionStorage on the region folder, RegionStore). Written mid-game, read back
/// and continued, they give exactly the days the session gives without the round trip (byte for byte). Damaged files
/// fail with a RegionFolderException naming the file and leave every file as it was; files from before steps 9b-9e load
/// with defaults and play on.
/// </summary>
public sealed class StorageRoundTripTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "regions-roundtrip-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    /// <summary>Gives cities and people groups mixed-case ids ("Carford" next to "greenfield", "Basic" next to "graduate"),
    /// whose ordinal order differs from the culture's: a file read back must keep the model's ordinal order.</summary>
    public static RegionScenario MixedCase(RegionScenario s)
    {
        string City(string id) => id.Length > 0 && (id[^1] % 2 == 0) ? char.ToUpperInvariant(id[0]) + id[1..] : id;
        string Group(string id) => id == "basic" ? "Basic" : id == "skilled" ? "Skilled" : id;
        var m = s.Manifest;
        foreach (var c in m.Cities) c.CityId = City(c.CityId);
        foreach (var l in m.Links) { l.A.CityId = City(l.A.CityId); l.B.CityId = City(l.B.CityId); }
        foreach (var g in m.WorldGateways) g.CityId = City(g.CityId);
        foreach (var g in m.Parameters.PeopleGroups) g.Id = Group(g.Id);
        foreach (var i in m.Parameters.Industries)
            i.JobsPerUnit = i.JobsPerUnit.ToDictionary(kv => Group(kv.Key), kv => kv.Value);
        foreach (var snap in s.LatestSnapshots)
        {
            snap.CityId = City(snap.CityId);
            foreach (var g in snap.People) g.GroupId = Group(g.GroupId);
            snap.People.Sort((a, b) => string.CompareOrdinal(a.GroupId, b.GroupId));
        }
        return s;
    }

    public static IEnumerable<object[]> Regions() => new[] { "chains", "staged-3", "staged-11", "big-8" }.Select(n => new object[] { n });

    private static RegionScenario Build(string name) => name switch
    {
        "chains" => WithRules(Scenarios.Build("chains")),
        "big-8" => BigRegions.Build(8, 2),
        _ => RandomStagedChainRegions.Build(int.Parse(name.Split('-')[1])),
    };

    private static RegionScenario WithRules(RegionScenario s)
    {
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        s.Manifest.Parameters.Congestion = new CongestionRule();
        return s;
    }

    /// <summary>Copies everything the mod keeps into a new region folder.</summary>
    public static RegionFolder ToFolder(IRegionStorage from, string root)
    {
        var folder = RegionFolder.Create(root, from.ReadRegion());
        foreach (var c in from.ReadCities()) folder.WriteCity(c);
        if (from.ReadSignals() is { } signals) folder.WriteSignals(signals);
        folder.WriteClock(from.ReadClock());
        foreach (var c in from.ReadRegion().Cities)
            if (from.ReadEstimate(c.CityId) is { } e) folder.WriteEstimate(e);
        return folder;
    }

    /// <summary>The stand-in game's saves through JSON (in CS2 these are the real saves).</summary>
    private static GameSaves Copy(GameSaves game) => RegionJson.FromBytes<GameSaves>(RegionJson.ToBytes(game));

    private static List<DayRecord> SecondHalf(PlaySession play, List<string> ids)
    {
        var days = new List<DayRecord>();
        days.AddRange(play.Play(15));
        play.Apply(new RegionChange { Good = play.Settings.Goods[0].Id, WorldPricePercent = 25, CityId = ids[1], UsePercent = 10, HomesPercent = 5, IndustryPercent = 10 });
        play.Switch(ids[^1]);
        days.AddRange(play.Play(15));
        play.Close();
        play.Load(ids[1]);
        days.AddRange(play.Play(10));
        play.Save();
        days.AddRange(play.Play(5));
        return days;
    }

    [Theory]
    [MemberData(nameof(Regions))]
    public void Written_read_back_and_continued_gives_exactly_the_same_days(string name)
    {
        var s = MixedCase(Build(name));
        var ids = s.Manifest.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var play = PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), s.Manifest, s.LatestSnapshots);
        play.Load(ids[0]);
        play.Play(20);
        play.Apply(new RegionChange { Good = play.Settings.Goods[^1].Id, WorldPricePercent = -20, CityId = ids[^1], CapacityPercent = -30 });
        play.Switch(ids[1]);
        play.Play(12);

        // Mid-game, with a city loaded: the mod's files go to disk and the session goes on from them.
        var folder = ToFolder(play.Storage, Path.Combine(_root, name));
        var fromDisk = new PlaySession(RegionFolder.Open(folder.Root), Copy(play.Game));
        var expected = SecondHalf(play, ids);
        var actual = SecondHalf(fromDisk, ids);
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
            Assert.Equal(Encoding.UTF8.GetString(RegionJson.ToBytes(expected[i])), Encoding.UTF8.GetString(RegionJson.ToBytes(actual[i])));
        // And what is on disk now reads back as what the session holds in memory.
        Assert.Equal(RegionJson.ToBytes(play.Clock), RegionJson.ToBytes(fromDisk.Clock));
        foreach (var id in ids)
            Assert.Equal(RegionJson.ToBytes(play.Storage.ReadEstimate(id)), RegionJson.ToBytes(fromDisk.Storage.ReadEstimate(id)));
    }

    [Fact]
    public void Sorted_dictionaries_come_back_in_ordinal_order()
    {
        var clock = new Regions.Mod.RegionClock();
        foreach (var k in new[] { "acre/Basic", "Bay/basic", "B-ay/x", "bay/Basic" }) clock.LoadedPopulation[k] = 1;
        var back = RegionJson.FromBytes<Regions.Mod.RegionClock>(RegionJson.ToBytes(clock));
        Assert.Equal(clock.LoadedPopulation.Keys, back.LoadedPopulation.Keys);
        back.LoadedPopulation["Aa"] = 2;
        Assert.Equal("Aa", back.LoadedPopulation.Keys.First());      // ordinal: upper case first
        Assert.Equal(RegionJson.ToBytes(clock), RegionJson.ToBytes(RegionJson.FromBytes<Regions.Mod.RegionClock>(RegionJson.ToBytes(clock))));
    }

    // ---- Damaged files ----

    private (PlaySession Play, RegionFolder Folder) Played(string scenario = "chains")
    {
        var s = WithRules(Scenarios.Build(scenario));
        var folder = RegionFolder.Create(Path.Combine(_root, "damaged-" + Guid.NewGuid().ToString("N")[..8]), new RegionManifest());
        var play = PlaySession.Start(folder, new GameSaves(), s.Manifest, s.LatestSnapshots);
        play.Load(s.Manifest.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal).First());
        play.Play(5);
        play.Save();
        play.Play(2);
        return (play, folder);
    }

    private static SortedDictionary<string, string> Files(RegionFolder folder) =>
        new(Directory.GetFiles(folder.Root, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText), StringComparer.Ordinal);

    public static IEnumerable<object[]> Damages() => new (string File, string Damage)[]
    {
        ("region.json", "truncated"), ("clock.json", "truncated"), ("signals.json", "truncated"), ("estimates/ironvale.json", "truncated"),
        ("cities/ironvale.json", "truncated"), ("estimates/ironvale.json", "wrong type"), ("region.json", "wrong type"),
        ("clock.json", "wrong type"), ("estimates/ironvale.json", "unknown field"), ("region.json", "unknown field"),
        ("estimates/ironvale.json", "null list"), ("region.json", "null block"), ("clock.json", "null list"),
        ("cities/ironvale.json", "null list"), ("signals.json", "null list"), ("estimates/ironvale.json", "other city"),
        ("region.json", "newer version"), ("estimates/ironvale.json", "empty"), ("region.json", "not json"),
    }.Select(d => new object[] { d.File, d.Damage });

    private static string Damage(string json, string damage) => damage switch
    {
        "truncated" => json[..(json.Length / 2)],
        "empty" => "",
        "not json" => "<?xml version=\"1.0\"?><region/>",
        "wrong type" => Replace(json, n => n is JsonObject o && o.ContainsKey("population") ? Set(o, "population", "many")
                                         : n is JsonObject r && r.ContainsKey("regionId") ? Set(r, "cities", 7)
                                         : n is JsonObject c && c.ContainsKey("day") ? Set(c, "day", "yesterday") : false),
        "unknown field" => Replace(json, n => n is JsonObject o && (o.ContainsKey("cityId") || o.ContainsKey("regionId")) ? Set(o, "colour", "red") : false),
        "null list" => Replace(json, n => n is JsonObject o && o.ContainsKey("people") ? Set(o, "people", null)
                                       : n is JsonObject c && c.ContainsKey("loadedPopulation") ? Set(c, "loadedPopulation", null)
                                       : n is JsonObject s && s.ContainsKey("signals") ? Set(s, "signals", null) : false),
        "null block" => Replace(json, n => n is JsonObject o && o.ContainsKey("economy") ? Set(o, "economy", null) : false),
        "other city" => Replace(json, n => n is JsonObject o && o.ContainsKey("cityId") ? Set(o, "cityId", "carford") : false),
        "newer version" => Replace(json, n => n is JsonObject o && o.ContainsKey("regionId") ? Set(o, "version", DataVersion.Current + 1) : false),
        _ => throw new ArgumentException(damage),
    };

    private static bool Set(JsonObject o, string key, JsonNode? value) { o[key] = value; return true; }

    /// <summary>Applies <paramref name="edit"/> to the first object (depth first) it accepts.</summary>
    private static string Replace(string json, Func<JsonNode, bool> edit)
    {
        var root = JsonNode.Parse(json)!;
        bool Visit(JsonNode? n)
        {
            if (n == null) return false;
            if (edit(n)) return true;
            if (n is JsonObject o) return o.Select(kv => kv.Value).ToList().Any(Visit);
            if (n is JsonArray a) return a.ToList().Any(Visit);
            return false;
        }
        Assert.True(Visit(root), "nothing to damage");
        return root.ToJsonString(RegionJson.Options);
    }

    [Theory]
    [MemberData(nameof(Damages))]
    public void A_damaged_file_fails_safely_with_its_name_and_nothing_is_written(string file, string damage)
    {
        var (play, folder) = Played();
        var path = Path.Combine(folder.Root, file);
        File.WriteAllText(path, Damage(File.ReadAllText(path), damage));
        var before = Files(folder);

        var ex = Record.Exception(() => { play.Play(1); play.Switch("ironvale"); play.Play(1); });
        var error = Assert.IsType<RegionFolderException>(ex);
        Assert.Contains(Path.GetFileName(file), error.Message);
        Assert.Equal(before, Files(folder));   // nothing was written: no garbage on disk, no half-done day
    }

    /// <summary>A region folder as written before steps 9b to 9e: no zoning, demand, visiting, stages, zones, city
    /// services, catch-up leftovers or visitor traffic. It loads with the defaults and plays on sanely.</summary>
    [Theory]
    [InlineData("corridor")]
    [InlineData("chains")]
    public void Files_from_before_9b_to_9e_load_with_defaults_and_play_on(string scenario)
    {
        var (play, folder) = Played(scenario);
        play.Close();
        string[] newer =
        {
            "zonedHomes", "zoned", "zonedLand", "demand", "visits", "raisedDemand", "serviceJobs", "shopJobs", "serviceShare", "otherJobs",
            "retailUse", "visitorSpending", "spendingAway", "visitorTrips", "outstanding", "progress", "owedIn", "stage", "householdUsePerPerson",
            "weightless", "local", "retailShare", "exportPrice", "zone", "serviceJobsPerHome", "zonedHousingRatio", "housingGrowth",
            "freeHousingTarget", "housingDemandUnemployment", "maxDepartureShare", "migrationMinGap", "initialExtractionLandRatio",
            "initialShopUtilisation", "salesHeadroom", "minLocalJobShare", "importVolumeThreshold", "referenceInputCost",
        };
        foreach (var file in Directory.GetFiles(folder.Root, "*.json", SearchOption.AllDirectories))
        {
            var node = JsonNode.Parse(File.ReadAllText(file))!;
            void Strip(JsonNode? n)
            {
                if (n is JsonObject o) { foreach (var k in newer) o.Remove(k); foreach (var kv in o.ToList()) Strip(kv.Value); }
                else if (n is JsonArray a) foreach (var x in a) Strip(x);
            }
            Strip(node);
            File.WriteAllText(file, node.ToJsonString(RegionJson.Options));
        }

        var reopened = new PlaySession(RegionFolder.Open(folder.Root), play.Game);
        var ids = reopened.Storage.ReadRegion().Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal).ToList();
        reopened.Load(ids[^1]);
        var days = reopened.Play(30);
        reopened.Switch(ids[0]);
        days.AddRange(reopened.Play(30));
        Assert.Equal(60, days.Count);
        foreach (var d in days)
            foreach (var c in d.Cities)
                foreach (var v in new[] { c.BuyApplied, c.SellApplied, c.Output, c.Use, c.Capacity, c.Companies, c.Population, c.Homes, c.Unemployment })
                    Assert.True(v == null || (double.IsFinite(v.Value) && v.Value >= -1e-6), $"day {d.Day} {c.CityId}/{c.Good}: {v}");
    }

    [Fact]
    public void A_state_that_is_not_finite_is_never_written()
    {
        var (play, folder) = Played();
        var estimate = folder.ReadEstimate("ironvale")!;
        estimate.Housing = double.NaN;
        var before = File.ReadAllBytes(folder.EstimatePath("ironvale"));
        var ex = Assert.Throws<RegionFolderException>(() => folder.WriteEstimate(estimate));
        Assert.Contains("ironvale.json", ex.Message);
        Assert.Equal(before, File.ReadAllBytes(folder.EstimatePath("ironvale")));
        Assert.Empty(Directory.GetFiles(folder.Root, "*.tmp", SearchOption.AllDirectories));
        GC.KeepAlive(play);
    }
}
