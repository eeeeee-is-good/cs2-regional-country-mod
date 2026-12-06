using System.Text.Json;
using Regions.Contracts;
using Regions.Mod;
using Regions.Simulator;
using Regions.Store;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9d: zones, shops, offices and demand (SIMULATOR ONLY; in the game the mod only reads zoned land and demand,
/// V-37 and V-38). Every industry belongs to a zone and grows only into free land of it; local jobs are city services
/// (per home) and shops that follow residents' spending; offices make a weightless good where graduates are; each city
/// has a demand figure per zone, worked out from what drives growth, and growth follows it.
/// </summary>
public class ZonesAndDemandTests
{
    private readonly ITestOutputHelper _out;
    public ZonesAndDemandTests(ITestOutputHelper output) => _out = output;

    private static CitySnapshot WithPeople(CitySnapshot s, ModelParameters p, double population, double? homes = null, double? zoned = null)
    {
        var defaults = p.PeopleGroups.Sum(g => g.DefaultPopulation);
        s.People = p.PeopleGroups.OrderBy(g => g.Id, StringComparer.Ordinal)
            .Select(g => new GroupObservation { GroupId = g.Id, Population = population * g.DefaultPopulation / defaults }).ToList();
        s.Housing = homes;
        s.ZonedHomes = zoned;
        return s;
    }

    /// <summary>One city of 6000 with a steel mill (600 a day of 900, using <paramref name="steelUse"/>), homes for 6300.</summary>
    private static RegionSimulation Town(double steelUse = 500, double zonedHomes = 1e9, Action<ModelParameters>? edit = null, double? worldKm = null)
    {
        var p = RegionDefaults.Parameters();
        edit?.Invoke(p);
        var s = new RegionScenario("town", "one city");
        s.Manifest.Parameters = p;
        s.City("town", "Town");
        if (worldKm is double km) s.WorldGateway("town", "oc-road", TransportMode.Road, km);
        s.Publish(WithPeople(new SyntheticCity("town").Gate("oc-road", TransportMode.Road).Resource("Steel", 600, steelUse, 900, 3).Capture(),
                             p, 6000, homes: 6300, zoned: zonedHomes));
        return RegionSimulation.From(s);
    }

    private static double Shops(CityModel c) => c.Industries["shops"].Companies;

    [Fact]
    public void Every_city_with_people_gets_shops_city_services_and_zoned_land_per_zone()
    {
        var sim = Town();
        var town = sim.City("town");
        var shops = town.Industries["shops"];
        Assert.Equal(6000 * 1.0, town.Use(RegionDefaults.Services), 6);                 // a unit of services a person (no finished goods here)
        Assert.Equal(town.Use(RegionDefaults.Services), shops.Output, 6);               // the shops sell it all...
        Assert.Equal(0.75, shops.Output / shops.Capacity, 9);                           // ...at 75% of their capacity
        Assert.Equal(0, town.Demand.Commercial, 9);                                     // so commercial demand starts at 0
        Assert.Equal(1.5 * shops.Companies, town.ZonedLand(ZoneType.Commercial, sim.Settings), 9);
        Assert.Equal(1.5 * 3, town.ZonedLand(ZoneType.Industrial, sim.Settings), 9);
        Assert.Equal(0, town.ZonedLand(ZoneType.Office, sim.Settings), 9);
        Assert.Equal(0.3 * 6300, town.People.Values.Sum(g => g.ServiceJobs), 6);       // city services per home
        Assert.Equal(0.09 * shops.Output, town.People.Values.Sum(g => g.ShopJobs), 6);

        // A finished good's retail counts toward the shops' sales by value: 0.05 food a person at 60, a quarter of it.
        var chains = RegionDefaults.Chains();
        var city = CityModel.FromSnapshot(WithPeople(new SyntheticCity("c").Gate("oc-road", TransportMode.Road).Resource("Food", 0, 300, null, 0).Capture(),
                                                     chains, 6000), chains);
        Assert.Equal(6000 * (1.0 + 0.05 * 60 * 0.25 / 10), city.Use(RegionDefaults.Services), 6);
        Assert.Equal(300, city.Use("Food"), 9);                                         // the food itself is not counted twice
    }

    [Fact]
    public void An_industry_grows_only_into_free_land_of_its_own_zone()
    {
        // The town needs more steel than its mill makes comfortably (850 of 900): local demand. Lots of free land of
        // every other zone, none industrial: the mill cannot grow. With industrial land, it does.
        RegionSimulation Run(double industrial)
        {
            var sim = Town(steelUse: 850);
            var town = sim.City("town");
            town.Zoned.Industrial = industrial; town.Zoned.Commercial = 100; town.Zoned.Office = 100; town.Zoned.Extraction = 100;
            sim.Run(120);
            return sim;
        }
        var none = Run(industrial: 3);
        Assert.True(none.City("town").Demand.Industrial > 0, $"industrial demand {none.City("town").Demand.Industrial}");
        Assert.Equal(3, none.Industry("town").Companies, 9);
        var some = Run(industrial: 6);
        Assert.True(some.Industry("town").Companies > 3.2, $"companies {some.Industry("town").Companies}");
        Assert.True(some.Industry("town").Companies <= 6 + 1e-9);
    }

    [Fact]
    public void Industry_grows_for_local_demand_not_for_export_chances()
    {
        // The world pays 150 for steel (its producer price is 100) and the town reaches a port: before step 9d the mill
        // grew on that selling premium. In CS2 export chances do not raise industrial demand, so it stays as it is.
        var exporter = Town(steelUse: 100, worldKm: 50, edit: p => p.Goods.Single(g => g.Id == "Steel").ExportPrice = 150);
        exporter.Run(120);
        _out.WriteLine($"exporter: {exporter.Industry("town").Companies:F2} companies, sells at {exporter.History[^1].Of("town").SellApplied:F1}, industrial demand {exporter.City("town").Demand.Industrial:F0}");
        Assert.True(exporter.History[^1].Of("town").SellApplied > 110);              // it does sell dear
        Assert.True(exporter.Industry("town").Companies <= 3 + 1e-9);
        Assert.True(exporter.City("town").Demand.Industrial < 0);
        // Its own city needing the steel does it.
        var local = Town(steelUse: 850, worldKm: 50);
        local.Run(120);
        Assert.True(local.Industry("town").Companies > 3.2, $"companies {local.Industry("town").Companies}");
    }

    [Fact]
    public void Shops_follow_spending_and_open_only_where_commercial_land_is_zoned()
    {
        // A business park opens (more local jobs per person): homes are built, people arrive, they spend in the shops.
        (CityModel Town, double ShopsBefore, double JobsBefore) Grow(double commercialLand)
        {
            var sim = Town();
            var town = sim.City("town");
            var before = (Shops(town), town.People.Values.Sum(g => g.ShopJobs));
            town.Zoned.Commercial = commercialLand * Shops(town);
            foreach (var g in town.People.Values) g.LocalJobsPerPerson += 0.1;
            sim.Run(600);
            return (town, before.Item1, before.Item2);
        }
        var zoned = Grow(commercialLand: 3);
        var full = Grow(commercialLand: 1);
        _out.WriteLine($"with land: {zoned.Town.TotalPopulation():F0} people, shops {zoned.ShopsBefore:F1} -> {Shops(zoned.Town):F1}, shop jobs {zoned.JobsBefore:F0} -> {zoned.Town.People.Values.Sum(g => g.ShopJobs):F0}, demand C {zoned.Town.Demand.Commercial:F0}");
        _out.WriteLine($"no land:   {full.Town.TotalPopulation():F0} people, shops {full.ShopsBefore:F1} -> {Shops(full.Town):F1}, shop jobs {full.JobsBefore:F0} -> {full.Town.People.Values.Sum(g => g.ShopJobs):F0}, demand C {full.Town.Demand.Commercial:F0}");
        Assert.True(zoned.Town.TotalPopulation() > 6600 && full.Town.TotalPopulation() > 6600, "both towns grow");
        // With land the shops open with the spending, and shop jobs grow with them.
        Assert.True(Shops(zoned.Town) > 1.1 * zoned.ShopsBefore);
        Assert.True(zoned.Town.People.Values.Sum(g => g.ShopJobs) > 1.15 * zoned.JobsBefore);
        // Without land none open: the shops sell what they can, and the spending they cannot serve shows as demand.
        Assert.Equal(full.ShopsBefore, Shops(full.Town), 9);
        Assert.True(full.Town.Demand.Commercial > 20, $"commercial demand {full.Town.Demand.Commercial}");
        Assert.True(full.Town.Demand.Commercial > zoned.Town.Demand.Commercial + 10);
    }

    [Fact]
    public void Shop_jobs_fall_with_a_lag_when_people_leave()
    {
        var sim = Town();
        var town = sim.City("town");
        sim.Run(10);
        double Jobs() => town.People.Values.Sum(g => g.ShopJobs);
        var before = Jobs();
        foreach (var g in town.People.Values) { g.Population *= 0.7; g.Employed *= 0.7; g.Unemployed *= 0.7; }   // 30% move away
        sim.Run(1);
        var next = Jobs();
        sim.Run(59);
        _out.WriteLine($"shop jobs {before:F0} -> {next:F0} (a day later) -> {Jobs():F0} (60 days)");
        // Spending falls less than the people: the city services stay, so fewer of those left are unemployed.
        Assert.True(next > 0.95 * before, "the shops do not shed their jobs at once");
        Assert.True(Jobs() < 0.9 * before && Jobs() < next - 0.05 * before, "but they follow the spending down");
        // The city services stay with the homes.
        Assert.Equal(0.3 * town.Housing, town.People.Values.Sum(g => g.ServiceJobs), 6);
    }

    [Fact]
    public void Residential_demand_falls_as_newly_zoned_homes_fill_the_open_jobs()
    {
        // Open jobs (a business park) but no land for homes: residential demand is high and stays so.
        var sim = Town(zonedHomes: 6300);
        var town = sim.City("town");
        foreach (var g in town.People.Values) g.LocalJobsPerPerson += 0.1;
        sim.Run(60);
        var tight = town.Demand.Residential;
        Assert.True(tight > 20, $"residential demand {tight}");
        Assert.Equal(6300, town.Housing, 6);
        // The player zones more: homes are built, people arrive, the open jobs are filled and demand falls.
        town.ZonedHomes = 1e9;
        sim.Run(900);
        _out.WriteLine($"residential demand {tight:F0} -> {town.Demand.Residential:F0}; homes 6300 -> {town.Housing:F0}");
        Assert.True(town.Housing > 7000);
        Assert.True(town.Demand.Residential < 10, $"residential demand {town.Demand.Residential}");
    }

    [Fact]
    public void Office_services_go_where_the_graduates_are()
    {
        // Two cities 100 km apart (too far to commute), each with one small office (100 a day) and using 300 a day of
        // office services, with room for 20 offices. Brainy, a university town, has 4,000 graduates, 1,600 of them out of
        // work; Plainville has 150, all employed. Offices need mostly graduates: Brainy's grow, take on what Plainville
        // cannot make, and Brainy becomes the office centre. (Nobody moves between them in this test: no migration.)
        var p = RegionDefaults.Parameters();
        p.Goods.Add(RegionDefaults.OfficeServicesGood());
        p.Industries.Add(RegionDefaults.Offices());
        p.People.MigrationRate = 0;
        var s = new RegionScenario("offices", "office centre");
        s.Manifest.Parameters = p;
        s.City("brainy", "Brainy").City("plainville", "Plainville");
        CitySnapshot City(string id, double basic, double skilled, double graduate) => new SyntheticCity(id).Gate("oc-road", TransportMode.Road)
            .Resource(RegionDefaults.OfficeServices, 90, 300, 100, 1)
            .People("basic", basic).People("skilled", skilled).People("graduate", graduate).Capture();
        var brainySnapshot = City("brainy", 2000, 2000, 4000);
        brainySnapshot.People.Single(g => g.GroupId == "graduate").Jobs = 2400;
        s.Publish(brainySnapshot);
        s.Publish(City("plainville", 5000, 2500, 150));
        s.Link("l1", "brainy", "oc-road", "plainville", "oc-road", TransportMode.Road, 100);
        var sim = RegionSimulation.From(s);
        // No land zoned for more homes: the offices can only draw on the graduates each city has (with room for newcomers,
        // an office's jobs would draw graduates in from abroad wherever it opened; PeopleDynamics.WorkforceCompanies).
        foreach (var c in sim.Cities.Values) { c.Zoned.Office = 20; c.ZonedHomes = c.Housing; }
        // Both offices are asked for three times what they can make, but only Brainy has free graduates: office demand
        // counts as far as they can staff a new office.
        Assert.All(sim.Cities.Values, c => Assert.Equal(1, PeopleDynamics.IndustryDemand(c, sim.Settings, c.Industries["offices"])));
        Assert.True(sim.City("brainy").Demand.Office > 50, $"Brainy's office demand {sim.City("brainy").Demand.Office}");
        Assert.Equal(0, sim.City("plainville").Demand.Office, 9);
        sim.Run(360);
        var brainy = sim.City("brainy"); var plain = sim.City("plainville");
        string Office(CityModel c) => $"{c.Companies(RegionDefaults.OfficeServices):F2} offices, makes {c.Output(RegionDefaults.OfficeServices):F0}, uses {c.Use(RegionDefaults.OfficeServices):F0}, demand O {c.Demand.Office:F0}";
        _out.WriteLine($"Brainy: {Office(brainy)}; Plainville: {Office(plain)}");
        // Brainy's offices grow most (about 5.6 to Plainville's 2.8: since new companies open at least
        // economy.minCompanyGrowth a period, Plainville's one office grows a little on its few free graduates too).
        Assert.True(brainy.Capacity(RegionDefaults.OfficeServices) > 1.8 * plain.Capacity(RegionDefaults.OfficeServices));
        Assert.True(brainy.Output(RegionDefaults.OfficeServices) > brainy.Use(RegionDefaults.OfficeServices) + 50, "Brainy sells office services to Plainville");
        // Nothing physical moved: the link carried nothing.
        var traffic = new Regions.Engine.LandedCostEngine().Traffic(sim.Scenario.ToState());
        Assert.Equal(0, traffic.Links["l1"].Flow, 9);
        Assert.True(traffic.SalesOf("brainy", RegionDefaults.OfficeServices) > 50);
    }

    [Fact]
    public void Zoning_changes_per_zone_in_the_play_session()
    {
        var play = PlaySessionTests.Start("corridor");
        play.Load("ironvale");
        var game = play.Game.Running!;
        var settings = play.Settings;
        var commercial = game.ZonedLand(ZoneType.Commercial, settings);
        var industrial = game.ZonedLand(ZoneType.Industrial, settings);
        var shops = game.Industries["shops"].Companies;
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", CommercialPercent = 50, OfficePercent = 100, ExtractionPercent = 100 });
        Assert.Equal(1.5 * commercial, game.ZonedLand(ZoneType.Commercial, settings), 6);
        Assert.Equal(industrial, game.ZonedLand(ZoneType.Industrial, settings), 9);
        Assert.Equal(0, game.ZonedLand(ZoneType.Office, settings), 9);                 // nothing built and nothing zoned: still nothing
        Assert.Equal(shops, game.Industries["shops"].Companies, 9);                    // zoning builds nothing by itself
        // Zoning less never demolishes: it only leaves no free land.
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", CommercialPercent = -60 });
        Assert.Equal(shops, game.Industries["shops"].Companies, 9);
        Assert.Equal(0, game.FreeLand(ZoneType.Commercial, settings), 9);
        // A closed city changes in the mod's estimate, not its save.
        var save = play.Game.Saves["carford"].City.ZonedLand(ZoneType.Commercial, settings);
        play.Apply(new RegionChange { Good = "Steel", CityId = "carford", CommercialPercent = 100 });
        Assert.Equal(2 * save, play.Storage.ReadEstimate("carford")!.ZonedLand(ZoneType.Commercial, settings), 6);
        Assert.Equal(save, play.Game.Saves["carford"].City.ZonedLand(ZoneType.Commercial, settings), 9);
    }

    [Fact]
    public void Demand_is_in_the_day_records_and_the_snapshot_and_shops_and_land_survive_a_save()
    {
        var play = PlaySessionTests.Start("chains");
        play.Load("carford");
        var days = play.Play(5);
        var carford = days[^1].Of("carford", "Cars");
        var game = play.Game.Running!;
        Assert.Equal(game.Demand.Residential, carford.DemandResidential!.Value, 9);
        Assert.Equal(game.Demand.Office, carford.DemandOffice!.Value, 9);
        Assert.True(days[^1].Of("greenfield", "Grain").DemandCommercial != null);       // closed cities too (the mod's estimate)
        Assert.All(days[^1].Cities, c => Assert.InRange(c.DemandIndustrial!.Value, -100, 100));
        // The game reports its demand (as CS2's bars, V-38) and its zoned land (V-37).
        var figures = play.Loaded!.ReadFigures();
        Assert.Equal(game.Demand.Commercial, figures.Demand!.Commercial, 9);
        Assert.Equal(game.ZonedLand(ZoneType.Commercial, play.Settings), figures.ZonedLand!.Commercial!.Value, 9);
        // Saved and loaded again, the city keeps its shops and its zoning.
        game.Zoned.Office = 42;
        var shops = game.Industries["shops"].Companies;
        play.Switch("millbrook");
        play.Switch("carford");
        var again = play.Game.Running!;
        Assert.Equal(42, again.ZonedLand(ZoneType.Office, play.Settings), 9);
        Assert.Equal(Math.Round(shops), again.Industries["shops"].Companies, 9);
        Assert.Equal(game.Industries["shops"].Capacity, again.Industries["shops"].Capacity, 6);
    }

    [Fact]
    public void Old_files_load_their_industry_space_becomes_zoned_land_and_industries_default_to_industrial()
    {
        // A city estimate from before step 9d: per-industry Space, no zoned land.
        var json = "{\"cityId\":\"old\",\"industries\":{\"steel-mill\":{\"industryId\":\"steel-mill\",\"good\":\"Steel\",\"companies\":4,\"capacityPerCompany\":300,\"space\":6,\"baseOutput\":1000,\"output\":1000}}}";
        var old = JsonSerializer.Deserialize<CityModel>(json, RegionJson.Options)!;
        var p = RegionDefaults.Parameters();
        Assert.Equal(6, old.ZonedLand(ZoneType.Industrial, p), 9);
        Assert.Equal(2, old.FreeLand(ZoneType.Industrial, p), 9);
        Assert.Equal(0, old.ZonedLand(ZoneType.Commercial, p), 9);
        // An industry saved before step 9d has no zone: industrial.
        var industry = JsonSerializer.Deserialize<IndustryDefinition>("{\"id\":\"x\",\"name\":\"X\",\"good\":\"Steel\",\"capacityPerCompany\":1,\"jobsPerUnit\":{},\"inputsPerUnit\":{}}", RegionJson.Options)!;
        Assert.Equal(ZoneType.Industrial, industry.Zone);
        // The defaults: farms, mines and oil wells are extractors; shops commercial; offices office.
        var chains = RegionDefaults.Chains();
        Assert.Equal(new[] { "farm", "oil-well", "ore-mine" }, chains.Industries.Where(i => i.Zone == ZoneType.Extraction).Select(i => i.Id).OrderBy(x => x));
        Assert.Equal("shops", chains.Industries.Single(i => i.Zone == ZoneType.Commercial).Id);
        Assert.Equal("offices", chains.Industries.Single(i => i.Zone == ZoneType.Office).Id);
    }

    [Fact]
    public void An_extractor_opens_whenever_a_lot_is_free_and_it_is_busy()
    {
        // Ironvale's ore mine (busy, 1200 of 1400) has no free lot at the start (CS2 fills them): it stays as it is. Zone
        // more extraction land and it opens mines, with no demand needed (the world buys the ore).
        RegionSimulation Run(double moreLand)
        {
            var s = Scenarios.Build("chains");
            var sim = RegionSimulation.From(s);
            var ironvale = sim.City("ironvale");
            ironvale.Zoned.Extraction = ironvale.ZonedLand(ZoneType.Extraction, sim.Settings) + moreLand;
            sim.Run(120);
            return sim;
        }
        Assert.Equal(3, Run(0).Industry("ironvale", "Ore").Companies, 6);
        var zoned = Run(2);
        Assert.True(zoned.Industry("ironvale", "Ore").Companies > 3.2, $"mines {zoned.Industry("ironvale", "Ore").Companies}");
        Assert.True(zoned.Industry("ironvale", "Ore").Companies <= 5 + 1e-9);
    }

    [Fact]
    public void The_sandbox_edits_zoned_land_per_city_and_shows_built_land_and_demand_as_estimates()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
        var a = Playground.Playground.Analyze(model);
        Assert.Empty(a.Errors);
        // Every city: shops on commercial land, demand near 0 in the balanced example.
        foreach (var c in model.Cities)
        {
            var e = a.Estimates[c.Id];
            Assert.True(e.Built.Commercial > 0, $"{c.Id} has shops");
            Assert.Equal(1.5 * e.Built.Commercial!.Value, e.Zoned.Commercial!.Value, 6);
            Assert.InRange(e.Demand.Residential, -100, 1e-6);
            Assert.Equal(0, e.Demand.Commercial, 6);
            Assert.InRange(e.Demand.Office, -100, 1e-6);
        }
        Assert.Equal(7, a.Estimates["carford"].Built.Office!.Value, 6);
        Assert.Equal(0, a.Estimates["greenfield"].Built.Office!.Value, 6);
        // Zoned land is editable per city and zone; an empty zone keeps its default.
        model.Cities.Single(c => c.Id == "greenfield").Zoned = new ZoneFigures { Office = 5 };
        a = Playground.Playground.Analyze(model);
        Assert.Equal(5, a.Estimates["greenfield"].Zoned.Office!.Value, 9);
        Assert.Equal(1.5 * a.Estimates["greenfield"].Built.Commercial!.Value, a.Estimates["greenfield"].Zoned.Commercial!.Value, 6);
        model.Cities.Single(c => c.Id == "greenfield").Zoned = new ZoneFigures { Office = -1 };
        Assert.Contains(Playground.Playground.Problems(model), x => x.Contains("zoned.office"));
        model.Cities.Single(c => c.Id == "greenfield").Zoned = null;

        // Zoning in "Make a change", in a play run.
        Playground.PlayResponse Act(Playground.PlayRequest r) { var x = Playground.Playground.Play(r); Assert.Empty(x.Errors); return x; }
        var w = Act(new Playground.PlayRequest { Action = "start", Model = model }).World;
        var before = w!.Mod.ReadEstimate("petrolia")!.ZonedLand(ZoneType.Commercial, model.Settings);
        w = Act(new Playground.PlayRequest { Action = "change", World = w, Change = new RegionChange { Good = "Oil", CityId = "petrolia", CommercialPercent = 40 } }).World;
        Assert.Equal(1.4 * before, w!.Mod.ReadEstimate("petrolia")!.ZonedLand(ZoneType.Commercial, model.Settings), 6);
        var bad = Playground.Playground.Play(new Playground.PlayRequest { Action = "change", World = w, Change = new RegionChange { Good = "Oil", CityId = "petrolia", OfficePercent = -200 } });
        Assert.NotEmpty(bad.Errors);
        // Old maps (no zoned land, industries with no zone) load with the defaults.
        var old = Playground.Playground.FromScenario(Scenarios.Build("G03"));
        Assert.All(old.Cities, c => Assert.Null(c.Zoned));
        Assert.Empty(Playground.Playground.Analyze(old).Errors);
    }

    /// <summary>The numbers in RegionsPlayground/README.md, "Try this" for zones and shops.</summary>
    [Fact]
    public void The_sandbox_try_this_for_zones_gives_the_numbers_in_the_readme()
    {
        // Load "chains", start, load Greenfield; make a change (Grain, Greenfield): capacity +100, homes +50 (and
        // commercial land -34: no free lots); play 200 days.
        (double People, double Shops, double Land, double Commercial) Run(double commercialPercent)
        {
            var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
            Playground.PlayResponse Act(Playground.PlayRequest r) { var x = Playground.Playground.Play(r); Assert.Empty(x.Errors); return x; }
            var w = Act(new Playground.PlayRequest { Action = "start", Model = model }).World;
            w = Act(new Playground.PlayRequest { Action = "load", City = "greenfield", World = w }).World;
            w = Act(new Playground.PlayRequest { Action = "change", World = w, Change = new RegionChange
                { Good = "Grain", CityId = "greenfield", CapacityPercent = 100, HomesPercent = 50, CommercialPercent = commercialPercent } }).World;
            var end = Act(new Playground.PlayRequest { Action = "play", Days = 200, World = w });
            var g = end.World!.Game.Running!;
            _out.WriteLine($"commercial land {commercialPercent:+0;-0;0}%: {g.TotalPopulation():F0} people, shops {g.Industries["shops"].Companies:F1} on {g.ZonedLand(ZoneType.Commercial, model.Settings):F1} lots, demand C {end.Days[^1].Of("greenfield", "Grain").DemandCommercial:F0}");
            return (g.TotalPopulation(), g.Industries["shops"].Companies, g.ZonedLand(ZoneType.Commercial, model.Settings), end.Days[^1].Of("greenfield", "Grain").DemandCommercial!.Value);
        }
        // Step 9e: visitors from Millbrook and tourists add to Greenfield's shops (before: 10,240 people, 58 shops, demand C
        // 90 without free lots).
        var zoned = Run(0);
        Assert.InRange(zoned.People, 10200, 10500);            // "from 8,000 to about 10,360 people"
        Assert.InRange(zoned.Shops, 58.8, 60);                 // "its shops from 48 to about 59 companies"
        Assert.Equal(72, zoned.Land, 6);                       // "of its 72 commercial lots"
        Assert.InRange(zoned.Commercial, 0, 10);               // "commercial demand stays near 0"
        var cut = Run(-34);
        Assert.InRange(cut.People, 10200, 10500);
        Assert.Equal(48, cut.Shops, 6);                        // "no shop opens"
        Assert.InRange(cut.Commercial, 90, 100);               // "commercial demand climbs to about 95"
    }

    [Fact]
    public void The_chains_example_starts_balanced_with_demand_near_zero()
    {
        var sim = RegionSimulation.From(Scenarios.Build("chains"));
        foreach (var c in sim.Cities.Values)
        {
            _out.WriteLine($"{c.CityId}: R {c.Demand.Residential:F1} C {c.Demand.Commercial:F1} I {c.Demand.Industrial:F1} O {c.Demand.Office:F1}, unemployment {c.UnemploymentRate():P1}");
            Assert.InRange(c.Demand.Residential, -100, 1e-6);   // no open jobs: no homes wanted
            Assert.Equal(0, c.Demand.Commercial, 6);             // the shops are 75% busy
            Assert.InRange(c.Demand.Office, -100, 1e-6);         // the offices are under 80% busy, and use is served
        }
        // A city whose factories make mostly for others has negative industrial demand: in CS2 industry grows for local
        // demand only (Carford's cars, Ironvale's steel). Millbrook's food plant makes for the region too.
        Assert.True(sim.City("carford").Demand.Industrial < 0);
        Assert.True(sim.City("ironvale").Demand.Industrial < 0);
    }

    [Fact]
    public void New_settings_are_checked()
    {
        var p = RegionDefaults.Chains();
        Assert.Empty(SettingsCheck.Problems(p));
        p.Goods.Single(g => g.Id == RegionDefaults.Services).Weightless = true;           // local and weightless at once
        p.Goods.Single(g => g.Id == "Steel").RetailShare = 0.5;                          // retail on a part
        p.People.ServiceJobsPerHome = -1;
        p.Economy.InitialShopUtilisation = 0;
        var problems = SettingsCheck.Problems(p);
        Assert.Contains(problems, x => x.Contains("goods[Services]: a good cannot be both local"));
        Assert.Contains(problems, x => x.Contains("goods[Steel].retailShare"));
        Assert.Contains(problems, x => x.Contains("people.serviceJobsPerHome"));
        Assert.Contains(problems, x => x.Contains("economy.initialShopUtilisation"));
    }
}
