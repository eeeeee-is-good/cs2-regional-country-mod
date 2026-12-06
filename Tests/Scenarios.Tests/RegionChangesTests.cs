using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: the region changes while it is played. A city is added (a new save brought in) or removed with its links; an
/// older save of a city is loaded (from day 30 while the region is at day 200: catch-up within its caps); a brand-new,
/// empty city joins; the player bulldozes the loaded city's only industry, and de-zones land below what is built. Each
/// keeps the region sane and its people accounted for (EverythingOnTests.Balanced; adding or removing a city brings or
/// takes exactly its own people).
/// </summary>
public class RegionChangesTests
{
    private static PlaySession Chains()
    {
        var s = Scenarios.Build("chains");
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        s.Manifest.Parameters.Congestion = new CongestionRule();
        return PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), s.Manifest, s.LatestSnapshots);
    }

    private static List<DayRecord> PlayBalanced(PlaySession play, int days)
    {
        var records = new List<DayRecord>();
        for (var i = 0; i < days; i++) EverythingOnTests.Balanced(play, () => records.AddRange(play.Play(1)), $"day {play.Clock.Day + 1}");
        return records;
    }

    private static CitySnapshot Harbour(double people, ModelParameters p)
    {
        var city = new SyntheticCity("harbour").Gate("oc-road", TransportMode.Road).People(people, p.PeopleGroups);
        if (people > 0) city.Resource("Food", 0, people * 0.05, null, 0).Resource("Cars", 0, people * 0.005, null, 0).Resource("Plastics", 400, 100, 500, 2);
        return city.Capture();
    }

    private static LinkEntry Road(string id, string a, string b, double km) => new()
    {
        LinkId = id, A = new EndpointRef { CityId = a, EndpointKey = "oc-road" }, B = new EndpointRef { CityId = b, EndpointKey = "oc-road" },
        Mode = TransportMode.Road, DistanceKm = km,
    };

    [Fact]
    public void A_city_added_mid_game_joins_with_its_own_people_and_trades_from_the_next_day()
    {
        var play = Chains();
        play.Load("carford");
        var days = PlayBalanced(play, 40);
        var before = EverythingOnTests.Accounted(play);
        var harbour = Harbour(5000, play.Settings);
        play.AddCity(new CityEntry { CityId = "harbour", DisplayName = "Harbour" }, harbour, new[] { Road("hc-road", "harbour", "carford", 50) });
        Assert.Equal(before + 5000, EverythingOnTests.Accounted(play), 6);          // its people came with it, from nowhere else
        Assert.Equal(40, play.Game.Saves["harbour"].Day);
        days.AddRange(PlayBalanced(play, 60));
        // Carford buys plastics from it now (it is nearer than Petrolia): it sells.
        Assert.True(days[^1].Of("harbour", "Plastics").RegionSell != null);
        play.Switch("harbour");
        days.AddRange(PlayBalanced(play, 30));
        EverythingOnTests.AssertSane(0, play.Settings, days);

        // Refused, with nothing written: a taken id, and a link to a city that is not in the region.
        Assert.Throws<ArgumentException>(() => play.AddCity(new CityEntry { CityId = "carford" }, new SyntheticCity("carford").Capture()));
        var cities = play.Storage.ReadRegion().Cities.Count;
        var ex = Assert.Throws<Regions.Engine.RegionStateException>(() => play.AddCity(new CityEntry { CityId = "nowhere" },
            new SyntheticCity("nowhere").Gate("oc-road", TransportMode.Road).Capture(), new[] { Road("nx", "nowhere", "atlantis", 10) }));
        Assert.Contains(ex.Problems, p => p.Contains("atlantis"));
        Assert.Equal(cities, play.Storage.ReadRegion().Cities.Count);
        Assert.Null(play.Storage.ReadEstimate("nowhere"));
    }

    [Fact]
    public void A_city_removed_mid_game_takes_its_links_and_people_and_the_rest_plays_on()
    {
        var play = Chains();
        play.Load("carford");
        PlayBalanced(play, 30);
        play.Switch("millbrook");                                                  // food is made in Millbrook
        PlayBalanced(play, 10);
        Assert.Throws<InvalidOperationException>(() => play.RemoveCity("millbrook"));   // loaded: close it first
        play.Switch("carford");
        var before = EverythingOnTests.Accounted(play);
        // Its people, and what its catch-up still owed (the catch-up goes with it).
        var leaving = play.Storage.ReadEstimate("millbrook")!.TotalPopulation()
                      + (play.Clock.Outstanding.TryGetValue("millbrook", out var owed) ? owed.People.Values.Sum() : 0);
        play.RemoveCity("millbrook");
        Assert.Equal(before - leaving, EverythingOnTests.Accounted(play), 6);
        var region = play.Storage.ReadRegion();
        Assert.DoesNotContain(region.Cities, c => c.CityId == "millbrook");
        Assert.DoesNotContain(region.Links, l => l.A.CityId == "millbrook" || l.B.CityId == "millbrook");   // gm-road, mc-road, mi-road
        Assert.Null(play.Storage.ReadEstimate("millbrook"));
        Assert.DoesNotContain(play.Storage.ReadCities(), c => c.CityId == "millbrook");
        Assert.DoesNotContain(play.Clock.CommuterLoads.Keys.Concat(play.Clock.VisitorTrips.Keys), k => k is "gm-road" or "mc-road" or "mi-road");
        Assert.DoesNotContain(play.Storage.ReadSignals()!.Signals, s => s.CityId == "millbrook");

        // Greenfield is now cut off from the others; Carford buys food from the world. Nothing breaks.
        var days = PlayBalanced(play, 60);
        play.Switch("greenfield");
        days.AddRange(PlayBalanced(play, 30));
        EverythingOnTests.AssertSane(0, play.Settings, days);
        Assert.DoesNotContain(days.SelectMany(d => d.Cities), c => c.CityId == "millbrook");
        Assert.True(days[^1].Of("carford", "Food").BuyApplied > 0);
    }

    [Fact]
    public void An_older_save_loaded_late_catches_up_within_its_caps()
    {
        var play = Chains();
        play.Load("ironvale");
        PlayBalanced(play, 30);
        play.Save();
        var dayThirty = RegionJsonCopy(play.Game.Saves["ironvale"]);                // the player keeps this save
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", CapacityPercent = 60, HomesPercent = 30, IndustryPercent = 50 });
        PlayBalanced(play, 70);
        play.Switch("carford");
        play.Apply(new RegionChange { Good = "Ore", WorldPricePercent = -30 });
        PlayBalanced(play, 100);
        Assert.Equal(200, play.Clock.Day);

        play.Close();
        play.Game.Saves["ironvale"] = dayThirty;                                    // ...and loads the old one at day 200
        var estimate = play.Storage.ReadEstimate("ironvale")!;
        var before = EverythingOnTests.Accounted(play);
        var plan = play.Load("ironvale")!;
        Assert.Equal(before, EverythingOnTests.Accounted(play), 6);                // the gap is still to come, not lost
        var settings = play.Settings;
        var old = dayThirty.City;
        // An industry the old save does not have (Ironvale started a car factory on its new industrial land) counts from 0.
        double Old(string id) => old.Industries.TryGetValue(id, out var i) ? Math.Round(i.Companies) : 0;
        foreach (var kv in plan.CompaniesLeave)
            Assert.True(kv.Value <= Math.Max(1, Math.Floor(settings.CatchUp.MaxCompanyShare * Old(kv.Key))), $"{kv.Key}: {kv.Value}");
        foreach (var kv in plan.DemandTargets)
            Assert.True(kv.Value - Old(kv.Key) <= Math.Max(1, Math.Floor(settings.CatchUp.MaxCompanyShare * Old(kv.Key))) + 1e-9);
        foreach (var kv in plan.HouseholdsLeave.Concat(plan.NewcomersOwed))
            Assert.True(kv.Value <= settings.CatchUp.MaxHouseholdShare * old.People[kv.Key].Population + 1e-6, $"{kv.Key}: {kv.Value}");
        Assert.False(plan.IsEmpty());                                              // it was well behind: something happens
        Assert.True(estimate.Industries["steel-mill"].Companies > old.Industries["steel-mill"].Companies);
        var days = PlayBalanced(play, 40);
        EverythingOnTests.AssertSane(0, play.Settings, days);
    }

    private static SavedCity RegionJsonCopy(SavedCity save) => Regions.Store.RegionJson.FromBytes<SavedCity>(Regions.Store.RegionJson.ToBytes(save));

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void A_brand_new_empty_city_joins_and_grows_only_where_the_player_zones(double people)
    {
        var play = Chains();
        play.Load("carford");
        PlayBalanced(play, 10);
        var empty = Harbour(people, play.Settings);
        play.AddCity(new CityEntry { CityId = "harbour", DisplayName = "New town" }, empty, new[] { Road("hc-road", "harbour", "carford", 20) });
        var days = PlayBalanced(play, 30);
        var closed = play.Storage.ReadEstimate("harbour")!;
        // Closed, it never zones by itself: at most its few free homes fill.
        Assert.True(closed.TotalPopulation() <= closed.Housing + 1e-9 && closed.Housing <= closed.ZonedHomes + 1e-9);
        Assert.True(closed.TotalPopulation() <= people * play.Settings.People.ZonedHousingRatio * play.Settings.People.InitialHousingRatio + 1e-9);

        play.Switch("harbour");
        days.AddRange(PlayBalanced(play, 30));
        play.Apply(new RegionChange { Good = "Food", CityId = "harbour", HomesPercent = 100 });
        play.Apply(new RegionChange { Good = "Food", CityId = "harbour", HomesAdded = 2000 });      // the player zones homes
        var homes = play.Game.Running!.Housing;
        days.AddRange(PlayBalanced(play, 120));
        var city = play.Game.Running!;
        Assert.True(city.Housing <= city.ZonedHomes + 1e-6);
        Assert.True(city.TotalPopulation() <= city.Housing + 1e-6);
        if (people == 0)
        {
            // Decided (step 9f): with no homes and no jobs, the stand-in builds nothing (homes follow open jobs, and city
            // services follow homes); in CS2 the game itself starts a new city. It stays empty, and nothing breaks.
            Assert.Equal(0, city.TotalPopulation());
            Assert.Equal(0, city.Housing);
        }
        else Assert.True(city.Housing > homes, $"homes {city.Housing}");          // homes follow its city services' open jobs
        play.Switch("carford");
        days.AddRange(PlayBalanced(play, 30));
        EverythingOnTests.AssertSane(0, play.Settings, days);
    }

    [Fact]
    public void Bulldozing_the_loaded_citys_only_industry_leaves_it_gone_and_the_city_holds()
    {
        var play = Chains();
        play.Load("greenfield");                                                   // farms only
        PlayBalanced(play, 10);
        var people = play.Game.Running!.TotalPopulation();
        play.Apply(new RegionChange { Good = "Grain", CityId = "greenfield", CapacityPercent = -100 });
        Assert.Equal(0, play.Game.Running.Companies("Grain"));
        var days = PlayBalanced(play, 60);
        Assert.Equal(0, play.Game.Running.Companies("Grain"));
        Assert.Equal(0, play.Game.Running.Output("Grain"));
        play.Switch("millbrook");                                                 // Millbrook's food plant buys grain from the world now
        days.AddRange(PlayBalanced(play, 60));
        play.Switch("greenfield");
        days.AddRange(PlayBalanced(play, 60));
        Assert.Equal(0, play.Game.Running.Companies("Grain"), 9);                  // never comes back by itself
        Assert.True(play.Game.Running.TotalPopulation() > 0.4 * people, $"{play.Game.Running.TotalPopulation()} of {people}");   // shrinks, then holds
        Assert.True(days[^1].Of("millbrook", "Food").Output > 0);
        EverythingOnTests.AssertSane(0, play.Settings, days);
    }

    [Fact]
    public void De_zoning_below_what_is_built_demolishes_nothing_and_stops_growth()
    {
        var play = Chains();
        play.Load("carford");
        PlayBalanced(play, 10);
        var city = play.Game.Running!;
        var homes = city.Housing;
        var companies = city.Industries.ToDictionary(kv => kv.Key, kv => kv.Value.Companies);
        play.Apply(new RegionChange
        {
            Good = "Cars", CityId = "carford", HomesPercent = -50, IndustryPercent = -60, CommercialPercent = -60, OfficePercent = -60, ExtractionPercent = -60,
        });
        foreach (var zone in new[] { ZoneType.Industrial, ZoneType.Commercial, ZoneType.Office })
            Assert.True(city.ZonedLand(zone, play.Settings) < city.BuiltLand(zone, play.Settings) || city.BuiltLand(zone, play.Settings) == 0);
        Assert.True(city.ZonedHomes < city.Housing);
        var days = PlayBalanced(play, 90);
        Assert.Equal(homes, city.Housing, 9);                                     // no homes built, none demolished
        foreach (var kv in city.Industries)
            Assert.True(kv.Value.Companies <= companies[kv.Key] + 1e-9, $"{kv.Key} grew on land that is no longer zoned");
        // Closed, its estimate does not grow either; loaded again, still nothing.
        play.Switch("ironvale");
        days.AddRange(PlayBalanced(play, 30));
        var estimate = play.Storage.ReadEstimate("carford")!;
        Assert.Equal(homes, estimate.Housing, 6);
        Assert.True(estimate.ZonedHomes < estimate.Housing);
        EverythingOnTests.AssertSane(0, play.Settings, days);
    }
}
