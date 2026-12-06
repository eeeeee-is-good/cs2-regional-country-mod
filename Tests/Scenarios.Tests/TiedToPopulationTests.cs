using Regions.Contracts;
using Regions.Mod;
using Regions.Playground;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Everything follows the population. In the sandbox a city's figures are worked out from its people where the map leaves
/// them empty (use from use per person plus its factories' inputs, capacity from companies, output from its workers), and
/// in every city with people other businesses' use follows the population during play (GoodsDynamics.FollowPopulation).
/// Zoning caps what can be built.
/// </summary>
public class TiedToPopulationTests
{
    /// <summary>Steel used by other businesses at 0.4 per person, a steel mill (300 a day, 2 jobs per unit) and a car
    /// factory that uses 2 steel per car.</summary>
    private static ModelParameters Settings()
    {
        var s = Playground.Playground.DefaultSettings();
        s.Visits = null;
        s.Goods = new List<GoodDefinition>
        {
            new() { Id = "Steel", Name = "Steel", ProducerPrice = 100, WorldPrice = 128, Modes = { TransportMode.Road }, BusinessUsePerPerson = 0.4 },
            new() { Id = "Cars", Name = "Cars", ProducerPrice = 400, WorldPrice = 440, Modes = { TransportMode.Road }, Stage = GoodStage.Finished, HouseholdUsePerPerson = 0.005 },
        };
        s.Industries = new List<IndustryDefinition>
        {
            new() { Id = "steel-mill", Name = "Steel mill", Good = "Steel", CapacityPerCompany = 300, JobsPerUnit = { ["basic"] = 1.2, ["skilled"] = 0.6, ["graduate"] = 0.2 } },
            new() { Id = "car-factory", Name = "Car factory", Good = "Cars", CapacityPerCompany = 50, JobsPerUnit = { ["basic"] = 3, ["skilled"] = 2, ["graduate"] = 1 }, InputsPerUnit = { ["Steel"] = 2 } },
        };
        return s;
    }

    private static PlaygroundModel Map(params PlaygroundCity[] cities)
    {
        var m = new PlaygroundModel { Settings = Settings(), Cities = cities.ToList() };
        for (var i = 1; i < cities.Length; i++)
            m.Links.Add(new PlaygroundLink { Id = $"l{i}", A = cities[0].Id, B = cities[i].Id, Mode = TransportMode.Road, DistanceKm = 50 });
        return m;
    }

    private static PlaygroundCity City(string id, double population, Dictionary<string, PlaygroundGood>? goods = null) =>
        new() { Id = id, Name = id, Population = population, Goods = goods ?? new() };

    [Fact]
    public void A_city_s_use_comes_from_its_people_so_a_city_twice_the_size_uses_twice_as_much()
    {
        var a = Playground.Playground.Analyze(Map(City("small", 10000), City("big", 20000)));
        Assert.Empty(a.Errors);
        Assert.Equal(4000, a.Cities["small"]["Steel"].Use!.Value, 6);       // 10000 x 0.4
        Assert.Equal(8000, a.Cities["big"]["Steel"].Use!.Value, 6);
        Assert.Equal(100, a.Cities["big"]["Cars"].Use!.Value, 6);           // households: 20000 x 0.005
        Assert.Equal(0, a.Cities["big"]["Steel"].Output!.Value);
    }

    [Fact]
    public void Output_comes_from_companies_and_the_workers_the_city_has()
    {
        // 10 mills: 3000 a day would need 6000 workers on top of the town's shops, services and other local jobs.
        var mills = new Dictionary<string, PlaygroundGood> { ["Steel"] = new() { Companies = 10 } };
        var small = Playground.Playground.Analyze(Map(City("hub", 50000), City("mill", 6000, mills)));
        var steel = small.Cities["mill"]["Steel"];
        Assert.Equal(3000, steel.Capacity!.Value, 6);
        Assert.InRange(steel.Output!.Value, 1, 2999);

        // The same mills in a town big enough to staff them run full.
        var big = Playground.Playground.Analyze(Map(City("hub", 50000), City("mill", 60000, new() { ["Steel"] = new() { Companies = 10 } })));
        Assert.Equal(3000, big.Cities["mill"]["Steel"].Output!.Value, 6);
        Assert.True(big.Cities["mill"]["Steel"].Output > steel.Output);
    }

    [Fact]
    public void A_factory_s_inputs_are_part_of_its_city_s_use()
    {
        // 4 car factories (200 cars a day at most), fully staffed in a city of 100000: they use 2 steel per car, on top of
        // the city's 0.4 per person. Steel is used though the map does not list it for the city.
        var a = Playground.Playground.Analyze(Map(City("hub", 50000), City("cars", 100000, new() { ["Cars"] = new() { Companies = 4 } })));
        var cars = a.Cities["cars"]["Cars"];
        Assert.Equal(200, cars.Output!.Value, 6);
        Assert.Equal(100000 * 0.4 + 200 * 2, a.Cities["cars"]["Steel"].Use!.Value, 6);
    }

    [Fact]
    public void A_typed_figure_is_used_as_it_is()
    {
        var typed = new Dictionary<string, PlaygroundGood> { ["Steel"] = new() { Output = 500, InputUse = 1234, Capacity = 600 } };
        var a = Playground.Playground.Analyze(Map(City("hub", 50000), City("typed", 6000, typed)));
        Assert.Equal(1234, a.Cities["typed"]["Steel"].Use!.Value, 6);
        Assert.Equal(500, a.Cities["typed"]["Steel"].Output!.Value, 6);
    }

    [Fact]
    public void Other_businesses_use_follows_the_population_during_play()
    {
        var p = RegionDefaults.Parameters();
        var s = new RegionScenario("follow", "business use follows people");
        s.Manifest.Parameters = p;
        s.City("a", "A");
        s.Publish(new SyntheticCity("a").Gate("oc-road", TransportMode.Road).Resource("Steel", 0, 1000, null, 0).Capture());
        var sim = RegionSimulation.From(s);
        sim.AttachPeople();
        var city = sim.City("a");
        var steel = city.Uses["Steel"];
        var perPerson = steel.BusinessUse / city.TotalPopulation();
        Assert.True(perPerson > 0);
        Assert.Equal(city.TotalPopulation(), steel.BusinessUsePopulation!.Value, 9);

        // Half the people leave: other businesses use half as much.
        foreach (var g in city.People.Values) g.Population /= 2;
        PeopleDynamics.BusinessesAndSpending(city, p);
        Assert.Equal(perPerson * city.TotalPopulation(), steel.BusinessUse, 9);

        // A boom in use (a change made during play, +50%) stays a boom per person as people come back.
        steel.BusinessUse *= 1.5;
        foreach (var g in city.People.Values) g.Population *= 2;
        GoodsDynamics.FollowPopulation(city);
        Assert.Equal(1.5 * perPerson * city.TotalPopulation(), steel.BusinessUse, 9);
    }

    [Fact]
    public void A_city_that_grows_into_its_zoned_land_uses_more_and_stops_at_the_zoning()
    {
        // A city with many open jobs (a staffed-short mill) and homes zoned for 10% more people than it has: people come,
        // its steel use follows them, and homes stop at the zoning.
        var mill = new Dictionary<string, PlaygroundGood> { ["Steel"] = new() { Companies = 20 } };
        var model = Map(City("hub", 50000), new PlaygroundCity { Id = "mill", Name = "mill", Population = 10000, Homes = 10000, ZonedHomes = 11000, Goods = mill });
        var start = Playground.Playground.Play(new PlayRequest { Action = "start", Model = model });
        Assert.True(start.Errors.Count == 0, string.Join("; ", start.Errors));
        var use0 = start.World!.Mod.ReadEstimate("mill")!.Use("Steel");
        var loaded = Playground.Playground.Play(new PlayRequest { Action = "load", City = "hub", World = start.World });
        var played = Playground.Playground.Play(new PlayRequest { Action = "play", World = loaded.World, Days = 200 });
        Assert.True(played.Errors.Count == 0, string.Join("; ", played.Errors));
        var mill1 = played.World!.Mod.ReadEstimate("mill")!;
        Assert.True(mill1.TotalPopulation() > 10000, $"population {mill1.TotalPopulation()}");
        Assert.True(mill1.Housing <= 11000 + 1e-6, $"homes {mill1.Housing}");
        Assert.True(mill1.TotalPopulation() <= 11000 + 1e-6);
        var steel = mill1.Uses["Steel"];
        Assert.Equal(mill1.TotalPopulation(), steel.BusinessUsePopulation!.Value, 6);
        Assert.True(mill1.Use("Steel") > 0 && use0 > 0);
    }
    /// <summary>A town of 10,000 that imports its steel (0.4 per person), with free industrial land for 10 mills, homes for
    /// <paramref name="zonedHomes"/> people, and a hub to import from.</summary>
    private static PlayResponse Town(double zonedHomes, double industrialLand, int days)
    {
        var town = new PlaygroundCity { Id = "town", Name = "town", Population = 10000, Homes = 10000, ZonedHomes = zonedHomes,
                                        Zoned = new ZoneFigures { Industrial = industrialLand } };
        var model = Map(new PlaygroundCity { Id = "hub", Name = "hub", Population = 50000, WorldGatewayKm = 100 }, town);
        var start = Playground.Playground.Play(new PlayRequest { Action = "start", Model = model });
        Assert.True(start.Errors.Count == 0, string.Join("; ", start.Errors));
        // The hub is loaded (played in the stand-in game); the town is a closed city, the mod's estimate.
        var loaded = Playground.Playground.Play(new PlayRequest { Action = "load", City = "hub", World = start.World });
        var played = Playground.Playground.Play(new PlayRequest { Action = "play", World = loaded.World, Days = days });
        Assert.True(played.Errors.Count == 0, string.Join("; ", played.Errors));
        return played;
    }

    [Fact]
    public void With_demand_free_land_and_room_for_people_a_city_starts_an_industry_and_grows()
    {
        // The town uses 4,000 steel a day and makes none: industrial demand. It zones land for mills and for 15,000 people.
        var day0 = Playground.Playground.Analyze(Map(new PlaygroundCity { Id = "hub", Name = "hub", Population = 50000, WorldGatewayKm = 100 },
            new PlaygroundCity { Id = "town", Name = "town", Population = 10000, Homes = 10000, ZonedHomes = 15000, Zoned = new ZoneFigures { Industrial = 10 } }));
        Assert.True(day0.Estimates["town"].Demand.Industrial > 0, $"industrial demand {day0.Estimates["town"].Demand.Industrial}");

        var played = Town(zonedHomes: 15000, industrialLand: 10, days: 200);
        var town = played.World!.Mod.ReadEstimate("town")!;
        var mill = Assert.Single(town.Industries.Values, i => i.Good == "Steel");
        Assert.True(mill.Companies > 1, $"mills {mill.Companies}");
        Assert.True(mill.Companies <= 10 + 1e-9, "never beyond the zoned land");
        Assert.True(town.Output("Steel") > 300, $"steel {town.Output("Steel")}");
        // Its jobs drew people in, into homes built on the zoned land.
        Assert.True(town.TotalPopulation() > 10100, $"population {town.TotalPopulation()}");
        Assert.True(town.Housing <= 15000 + 1e-6);
    }

    [Fact]
    public void Without_land_zoned_for_it_nothing_is_built()
    {
        // Same town, no industrial land: it keeps importing, and makes nothing.
        var noLand = Town(zonedHomes: 15000, industrialLand: 0, days: 120).World!.Mod.ReadEstimate("town")!;
        Assert.Equal(0, noLand.Output("Steel"));
        Assert.DoesNotContain(noLand.Industries.Values, i => i.Good == "Steel" && i.Companies > 0);
    }

    [Fact]
    public void Without_room_for_workers_factories_stay_small()
    {
        // Industrial land but no room for newcomers (homes zoned = homes built, all full) and few unemployed: a mill needs
        // 600 workers, so at most what the town's own unemployed can staff opens.
        var full = Town(zonedHomes: 10000, industrialLand: 10, days: 200).World!.Mod.ReadEstimate("town")!;
        var room = Town(zonedHomes: 15000, industrialLand: 10, days: 200).World!.Mod.ReadEstimate("town")!;
        Assert.True(full.Companies("Steel") < room.Companies("Steel"), $"{full.Companies("Steel")} vs {room.Companies("Steel")}");
        Assert.True(full.TotalPopulation() <= 10000 * 1.06, $"population {full.TotalPopulation()}");
    }
}
