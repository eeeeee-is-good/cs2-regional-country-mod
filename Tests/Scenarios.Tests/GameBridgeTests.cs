using System.Text.Json;
using Regions.Contracts;
using Regions.Engine;
using Regions.Playground;
using Regions.Store;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Plan step 12: the sandbox connects real cities. It reads what the mod wrote in the game (ModsData/Regions/_readings),
/// makes a map of them, and writes the region file the mod reads, with the game's connection keys. These tests use a
/// temporary user data folder (REGIONS_USERDATA), never the game's.
/// </summary>
[Collection("GameBridge")]   // REGIONS_USERDATA is process-wide: these tests never run in parallel with each other
public class GameBridgeTests : IDisposable
{
    private readonly string _userData = Path.Combine(Path.GetTempPath(), "regions-bridge-" + Guid.NewGuid().ToString("N"));

    public GameBridgeTests()
    {
        Environment.SetEnvironmentVariable("REGIONS_USERDATA", _userData);
        Directory.CreateDirectory(GameBridge.Readings);
        // Two cities as the mod writes them: Ironton makes steel and has a highway and a railway; Portsmouth uses steel and
        // has a highway, a railway and a harbour. Coal is a good only Ironton reports; Meals a shop good (not tradable).
        WriteCity("ironton", "Ironton", 20000, new[] { ("road@-1520,430", TransportMode.Road), ("rail@200,-3000", TransportMode.Rail) },
            ("Steel", 5000, 800, 5200, 20, 300f), ("Coal", 0, 2000, null, 0, 50f));
        WriteCity("portsmouth", "Portsmouth", 50000, new[] { ("road@4000,10", TransportMode.Road), ("rail@-100,2500", TransportMode.Rail), ("ship@6000,6000", TransportMode.Ship) },
            ("Steel", 0, 3000, null, 0, 300f), ("Meals", 900, 900, null, 0, 20f), ("Lodging", 50, 40, null, 0, 80f));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("REGIONS_USERDATA", null);
        if (Directory.Exists(_userData)) Directory.Delete(_userData, true);
    }

    private void WriteCity(string id, string name, int population, (string Key, TransportMode Mode)[] connections,
                           params (string Good, double Output, double Use, double? Capacity, int Companies, float Price)[] goods)
    {
        var snapshot = new CitySnapshot
        {
            CityId = id, Seq = 3, GameDays = 40,
            Resources = goods.Select(g => new ResourceObservation
            {
                ResourceId = g.Good, RealizedOutputPerGameDay = g.Output, InputUsePerGameDay = g.Use, CapacityEstimatePerGameDay = g.Capacity, ProducerCompanyCount = g.Companies,
            }).OrderBy(r => r.ResourceId, StringComparer.Ordinal).ToList(),
            OutsideConnections = connections.Select(c => new OutsideConnectionInfo { EndpointKey = c.Key, Kind = ConnectionKind.Transport, TransportModes = { c.Mode } })
                .OrderBy(c => c.EndpointKey, StringComparer.Ordinal).ToList(),
            People = new[] { "educated", "highlyEducated", "poorlyEducated", "uneducated", "wellEducated" }
                .Select(g => new GroupObservation { GroupId = g, Population = population / 5.0 }).ToList(),
        };
        File.WriteAllBytes(Path.Combine(GameBridge.Readings, id + ".snapshot.json"), RegionJson.ToBytes(snapshot));
        var reading = new
        {
            cityName = name, population, education = new[] { 4000, 4000, 4000, 4000, 4000 }, householdsCounted = true,
            goods = goods.Select(g => new
            {
                resource = g.Good, produced = (int)g.Output, producerCompanies = g.Companies, productionWithCurrentWorkers = (int)(g.Capacity ?? 0),
                currentWorkers = g.Companies * 40, shopCompanies = g.Good == "Meals" ? 10 : 0, price = g.Price, weight = 1f, tradable = g.Good != "Meals",
                leisure = g.Good == "Lodging",
            }),
            connections = connections.Select(c => new { key = c.Key, modes = new[] { c.Mode.ToString() }, goods = true }),
        };
        File.WriteAllText(Path.Combine(GameBridge.Readings, id + ".reading.json"), JsonSerializer.Serialize(reading));
    }

    private static PlaygroundModel Linked()
    {
        var model = GameBridge.NewRegion(new[] { "ironton", "portsmouth" });
        model.Links.Add(new PlaygroundLink { Id = "link-1", A = "ironton", B = "portsmouth", Mode = TransportMode.Rail, DistanceKm = 120 });
        return model;
    }

    [Fact]
    public void The_sandbox_lists_the_cities_the_mod_read_with_their_connections()
    {
        var cities = GameBridge.Cities();
        Assert.Equal(new[] { "ironton", "portsmouth" }, cities.Select(c => c.Id).OrderBy(x => x));
        var portsmouth = cities.Single(c => c.Id == "portsmouth");
        Assert.Equal("Portsmouth", portsmouth.Name);
        Assert.Equal(50000, portsmouth.Population);
        Assert.Equal(3, portsmouth.Connections.Count);
        Assert.Contains(portsmouth.Connections, c => c.Key == "ship@6000,6000" && c.Modes.Single() == TransportMode.Ship);
    }

    [Fact]
    public void A_new_region_has_the_game_cities_figures_and_the_game_s_goods()
    {
        var model = GameBridge.NewRegion(new[] { "ironton", "portsmouth" });
        Assert.All(model.Cities, c => Assert.NotNull(c.Game));
        var ironton = model.Cities.Single(c => c.Id == "ironton");
        Assert.Equal("Ironton", ironton.Game!.SaveRef);
        Assert.Equal(5000, ironton.Goods["Steel"].Output);                      // typed: the game's figure, not worked out
        var steel = model.Settings.Goods.Single(g => g.Id == "Steel");
        Assert.Equal(300, steel.ProducerPrice);                                  // the game's fixed price
        Assert.Equal(300, steel.ExportPrice);
        Assert.True(model.Settings.Goods.Single(g => g.Id == "Meals").Local);    // a shop good: not traded
        Assert.True(model.Settings.Goods.Single(g => g.Id == "Lodging").Local);  // a leisure good, though the game calls it tradable
        Assert.Equal(5, model.Settings.PeopleGroups.Count);
        Assert.Empty(Playground.Playground.Problems(model));                                // the sandbox can analyse and play it
        var analysis = Playground.Playground.Analyze(model);
        Assert.Empty(analysis.Errors);
    }

    [Fact]
    public void Saving_writes_a_region_the_mod_can_read_with_the_game_s_connection_keys()
    {
        var model = Linked();
        model.Links[0].EndpointB = "rail@-100,2500";
        var (folder, problems) = GameBridge.SaveRegion("test-region", model);
        Assert.Empty(problems);
        var region = RegionFolder.Open(folder);
        var manifest = region.ReadRegion();
        Assert.Equal("test-region", manifest.RegionId);
        Assert.Equal("Ironton", manifest.Cities.Single(c => c.CityId == "ironton").SaveRef);
        var link = Assert.Single(manifest.Links);
        Assert.Equal("rail@200,-3000", link.A.EndpointKey);                       // the only rail connection of Ironton
        Assert.Equal("rail@-100,2500", link.B.EndpointKey);
        Assert.Equal(2, region.ReadCities().Count);                               // both cities' latest figures are in it

        // What the mod works out in the game: Portsmouth's steel comes from Ironton, by rail.
        var state = region.LoadState();
        var quote = new LandedCostEngine().Quote(state, new QuoteRequest { DestCityId = "portsmouth", ResourceId = "Steel" });
        var best = quote.Offers[quote.SelectedOfferIndex!.Value];
        Assert.Equal(OriginKind.City, best.OriginKind);
        Assert.Equal("ironton", best.OriginCityId);

        // Opened again, the map has the same cities, positions, link and connection keys.
        var opened = GameBridge.OpenRegion("test-region");
        Assert.Equal(model.Cities.Select(c => (c.Id, c.X, c.Y)), opened.Cities.Select(c => (c.Id, c.X, c.Y)));
        Assert.Equal("rail@-100,2500", opened.Links.Single().EndpointB);
        Assert.Contains(GameBridge.Regions(), r => r.Id == "test-region");
    }

    [Fact]
    public void Saving_refuses_what_the_mod_could_not_use_and_writes_nothing()
    {
        var model = Linked();
        model.Links[0].Mode = TransportMode.Ship;                                 // Ironton has no harbour
        var (folder, problems) = GameBridge.SaveRegion("bad", model);
        Assert.Contains(problems, p => p.Contains("Ironton has no Ship connection"));
        Assert.False(Directory.Exists(folder));

        var madeUp = Linked();
        madeUp.Cities.Add(new PlaygroundCity { Id = "nowhere", Name = "Nowhere" });
        Assert.Contains(GameBridge.SaveRegion("bad", madeUp).Problems, p => p.Contains("Nowhere: not a game city"));

        var twins = Linked();
        twins.Cities[1].Game!.SaveRef = "Ironton";
        Assert.Contains(GameBridge.SaveRegion("bad", twins).Problems, p => p.Contains("two cities are called 'Ironton'"));

        Assert.Contains(GameBridge.SaveRegion("_readings", Linked()).Problems, p => p.Contains("region's id"));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Saving_again_updates_the_region_and_keeps_newer_figures()
    {
        var model = Linked();
        var (folder, _) = GameBridge.SaveRegion("test-region", model);
        var region = RegionFolder.Open(folder);
        // The mod published Ironton again in the game (seq 7): saving the region again must not put seq 3 back.
        var newer = region.ReadCities().Single(c => c.CityId == "ironton");
        newer.Seq = 7;
        region.WriteCity(newer);
        model.Links[0].DistanceKm = 150;
        var (_, problems) = GameBridge.SaveRegion("test-region", model);
        Assert.Empty(problems);
        Assert.Equal(7, region.ReadCities().Single(c => c.CityId == "ironton").Seq);
        Assert.Equal(150, region.ReadRegion().Links.Single().DistanceKm);
    }
}

[CollectionDefinition("GameBridge", DisableParallelization = true)]
public class GameBridgeCollection { }
