using Regions.Contracts;
using Regions.Mod;
using Regions.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9b: population. Every city has local jobs (shops and services) that follow its people; homes are built where
/// jobs are open, only on land zoned for homes; departures are capped per period; understaffed industries make less.
/// So a one-industry town whose industry loses its buyers shrinks but does not empty out, growth stops at the zoned
/// land or when the open jobs are filled, and a small town cannot run more factories than its people can staff.
/// </summary>
public class PopulationTests
{
    private readonly ITestOutputHelper _out;
    public PopulationTests(ITestOutputHelper output) => _out = output;

    /// <summary>Gives a snapshot people (split like the groups' default populations), homes and zoned land.</summary>
    private static CitySnapshot WithPeople(CitySnapshot s, ModelParameters p, double population, double? homes = null, double? zoned = null)
    {
        var defaults = p.PeopleGroups.Sum(g => g.DefaultPopulation);
        s.People = p.PeopleGroups.OrderBy(g => g.Id, StringComparer.Ordinal)
            .Select(g => new GroupObservation { GroupId = g.Id, Population = population * g.DefaultPopulation / defaults }).ToList();
        s.Housing = homes;
        s.ZonedHomes = zoned;
        return s;
    }

    /// <summary>
    /// The user's repro: a town of 6000 whose steel mill (33 companies, 10000 a day, about 20000 jobs) sells to nobody:
    /// its neighbour barely uses steel and it has no world connection.
    /// </summary>
    private static RegionSimulation SteelTown(Action<ModelParameters>? edit = null)
    {
        var p = RegionDefaults.Parameters();
        edit?.Invoke(p);
        var s = new RegionScenario("steeltown", "one-industry town") { };
        s.Manifest.Parameters = p;
        s.City("steeltown", "Steeltown").City("village", "Village");
        s.Publish(new SyntheticCity("steeltown").Gate("oc-road", TransportMode.Road).Resource("Steel", 10000, 100, 10000, 33).Capture());
        s.Publish(new SyntheticCity("village").Gate("oc-road", TransportMode.Road).Resource("Steel", 0, 200, null, 0).Capture());
        s.Link("l1", "steeltown", "oc-road", "village", "oc-road", TransportMode.Road, 80);
        var sim = RegionSimulation.From(s);
        sim.AttachPeople();
        return sim;
    }

    [Fact]
    public void A_one_industry_town_whose_industry_loses_its_buyers_shrinks_but_does_not_empty_out()
    {
        var sim = SteelTown();
        var town = sim.City("steeltown");
        var start = town.TotalPopulation();
        // The industry covers everyone: local jobs (city services, shops and others) are the minimum share per person, or a
        // little more (step 9d: city services and shops alone come to about 0.41 per person).
        double Local(Regions.Mod.GroupState g) => g.OtherJobs + g.ServiceJobs + g.ShopJobs;
        Assert.All(town.People.Values, g => Assert.InRange(Local(g) / g.Population, sim.Settings.People.MinLocalJobShare - 1e-9, 0.45));
        var services = town.People.Values.Sum(g => g.ServiceJobs);

        var population = new List<double>();
        for (var i = 0; i < 360; i++) { sim.Run(1); population.Add(town.TotalPopulation()); }
        _out.WriteLine($"population {start} -> day 120 {population[119]:F0} -> day 360 {population[^1]:F0}; mill output {sim.Industry("steeltown").Output:F0}");

        Assert.True(sim.Industry("steeltown").Output < 2000, "the mill shrinks to what it can sell");
        // It never empties out: the old model went 6000 -> 366 in 120 days. Since step 9d the city services of its homes
        // stay (homes are never demolished) while shop jobs follow the spending that is left; they hold about
        // services / (1 - EmigrationThreshold - shop jobs per person) of the start.
        Assert.True(population[119] > 0.5 * start, $"day 120: {population[119]}");
        Assert.True(population[^1] > 0.44 * start, $"day 360: {population[^1]}");
        Assert.True(Math.Abs(population[^1] - population[^61]) < 0.01 * start, "the decline has stopped");
        // Its city services are still there (a few more: homes were built in its first days, while jobs were open); its
        // shops shrank with the spending.
        Assert.True(town.People.Values.Sum(g => g.ServiceJobs) >= services - 1e-6);
        Assert.True(town.People.Values.Sum(g => g.ShopJobs) < 0.7 * 0.09 * start, "shop jobs fell with the people and their spending");
    }

    [Fact]
    public void Departures_are_capped_per_period()
    {
        var sim = SteelTown();
        var town = sim.City("steeltown");
        var share = sim.Settings.People.MaxDepartureShare;
        for (var i = 0; i < 120; i++)
        {
            var before = town.People.Values.ToDictionary(g => g.GroupId, g => g.Population);
            var left = town.InternalDepartures + town.InternationalDepartures;
            sim.Run(1);
            var gone = town.InternalDepartures + town.InternationalDepartures - left;
            Assert.True(gone <= share * before.Values.Sum() + 1e-6, $"period {i}: {gone} left of {before.Values.Sum()}");
            foreach (var g in town.People.Values)   // no arrivals here, so the fall is the group's departures
                Assert.True(before[g.GroupId] - g.Population <= share * before[g.GroupId] + 1e-6, $"period {i} {g.GroupId}");
        }
        Assert.True(town.InternationalDepartures + town.InternalDepartures > 0);
    }

    [Fact]
    public void The_game_stand_ins_own_emigration_is_not_capped()
    {
        var play = PlaySessionTests.Start("corridor", edit: s => s.Effects.CatchUp = false);
        play.Load("carford");
        var game = play.Game.Running!;
        // The shops and the other local businesses close: mass unemployment. (Before step 9d all local jobs were one
        // figure per person, and halving it was enough; city services now stay with the homes.)
        foreach (var g in game.People.Values) g.LocalJobsPerPerson = 0;
        game.Industries["shops"].Companies = 0;
        var before = game.TotalPopulation();
        play.Play(1);
        Assert.True(before - game.TotalPopulation() > play.Settings.People.MaxDepartureShare * before,
                    $"{before} -> {game.TotalPopulation()}: the game decides who leaves the loaded city");
    }

    /// <summary>One city, no links: open jobs come from a business park (more local jobs per person).</summary>
    private static RegionSimulation Lonely(double zonedHomes)
    {
        var p = RegionDefaults.Parameters();
        var s = new RegionScenario("lonely", "one city");
        s.Manifest.Parameters = p;
        s.City("town", "Town");
        s.Publish(WithPeople(new SyntheticCity("town").Gate("oc-road", TransportMode.Road).Resource("Steel", 600, 500, 900, 3).Capture(),
                             p, 6000, homes: 6300, zoned: zonedHomes));
        var sim = RegionSimulation.From(s);
        return sim;
    }

    [Fact]
    public void Homes_are_built_while_jobs_are_open_and_stop_when_they_are_filled_and_population_follows()
    {
        var sim = Lonely(zonedHomes: 1e9);
        var town = sim.City("town");
        sim.Run(20);
        Assert.Equal(6300, town.Housing, 6);                       // no open jobs: nothing is built
        foreach (var g in town.People.Values) g.LocalJobsPerPerson += 0.1;   // a business park: open jobs
        var homes = new List<double>(); var people = new List<double>();
        // Newcomers use steel too (other businesses' use follows the population), so the mill grows with them and the
        // town grows longer than it did when use stayed fixed: about 12,250 people after some 2,000 days, from 6,000.
        const int Days = 3000;
        for (var i = 0; i < Days; i++) { sim.Run(1); homes.Add(town.Housing); people.Add(town.TotalPopulation()); }
        _out.WriteLine($"homes 6300 -> {homes[49]:F0} (day 50) -> {homes[^1]:F0}; people 6000 -> {people[49]:F0} -> {people[^1]:F0}; mill {sim.Industry("town").Companies:F2} companies, out {sim.Industry("town").Output:F0}, wanted {sim.Industry("town").WantedOutput:F0}, use {town.Use("Steel"):F0}, land {town.ZonedLand(ZoneType.Industrial, sim.Settings):F1}");
        Assert.True(homes[49] > 6300 && people[49] > 6000, "homes and people grow with the open jobs");
        Assert.True(homes.Zip(homes.Skip(1)).All(x => x.Second >= x.First - 1e-9), "homes never shrink");
        Assert.True(homes.Zip(homes.Skip(1)).All(x => x.Second - x.First <= sim.Settings.People.HousingGrowth * x.First + 1e-9), "at most HousingGrowth a period");
        // Growth stops when the open jobs are filled: newcomers bring fewer than one local job each (other local jobs,
        // city services for their homes and shop jobs for their spending). (Vacancies close geometrically, so the last
        // few homes trickle in.) Here everyone has a job at about industry jobs / (1 - local jobs per person), group by
        // group.
        Assert.True(homes[^1] - homes[^51] < 0.001 * homes[^1], $"homes {homes[^51]} -> {homes[^1]}");
        Assert.True(Math.Abs(people[^1] - people[^51]) < 0.001 * people[^1]);
        Assert.True(town.Vacancies() < 0.001 * people[^1], $"vacancies {town.Vacancies()}");
        // Shops count at their workplaces too (what they would sell with all their workers).
        double ShopPlaces(GroupState g) => town.Industries.Values.Where(i => CityModel.ZoneOf(sim.Settings, i.IndustryId) == ZoneType.Commercial)
            .Sum(i => Math.Max(i.Output, i.WantedOutput ?? i.Output) * PeopleDynamics.JobsPerUnit(sim.Settings, i.IndustryId, g.GroupId));
        var expected = town.People.Values.Sum(g => Steel(town, sim.Settings, g) / (1 - (g.OtherJobs + g.ServiceJobs + ShopPlaces(g)) / g.Population));
        _out.WriteLine($"expected {expected:F0}, people {people[^1]:F0}");
        Assert.Equal(expected, people[^1], 0.01 * expected);
    }

    /// <summary>A group's local jobs (step 9d): other local businesses, city services and shops.</summary>
    private static double Local(GroupState g) => g.OtherJobs + g.ServiceJobs + g.ShopJobs;
    /// <summary>A group's jobs in industry (not shops): its workplaces, at what each would make with all its workers.</summary>
    private static double Steel(CityModel c, ModelParameters p, GroupState g) =>
        c.Industries.Values.Where(i => CityModel.ZoneOf(p, i.IndustryId) != ZoneType.Commercial)
            .Sum(i => Math.Max(i.Output, i.WantedOutput ?? i.Output) * PeopleDynamics.JobsPerUnit(p, i.IndustryId, g.GroupId));

    [Fact]
    public void Growth_stays_bounded_over_a_long_run()
    {
        var sim = Lonely(zonedHomes: 1e9);
        var town = sim.City("town");
        // A city of shops: every newcomer brings about 0.9 local jobs (others, plus city services and shops).
        foreach (var g in town.People.Values) g.LocalJobsPerPerson = 0.9 - (g.ServiceJobs + g.ShopJobs) / g.Population;
        sim.Run(3000);
        // Where everyone has a job: people = industry jobs / (1 - local jobs per person), group by group.
        var bound = town.People.Values.Sum(g => Steel(town, sim.Settings, g) / (1 - Local(g) / g.Population));
        _out.WriteLine($"people {town.TotalPopulation():F0}, homes {town.Housing:F0}, bound {bound:F0}");
        Assert.True(double.IsFinite(town.TotalPopulation()) && town.TotalPopulation() <= 1.05 * Math.Max(bound, 6000));
        var before = town.TotalPopulation();
        sim.Run(100);
        Assert.True(Math.Abs(town.TotalPopulation() - before) < 0.001 * before, "settled");
    }

    [Fact]
    public void Homes_are_never_built_beyond_the_zoned_land()
    {
        var sim = Lonely(zonedHomes: 6600);
        var town = sim.City("town");
        foreach (var g in town.People.Values) g.LocalJobsPerPerson += 2000 / g.Population;  // lots of open jobs
        for (var i = 0; i < 200; i++)
        {
            sim.Run(1);
            Assert.True(town.Housing <= 6600 + 1e-6, $"period {i}: {town.Housing} homes on land zoned for 6600");
        }
        Assert.Equal(6600, town.Housing, 6);
        Assert.Equal(6600, town.ZonedHomes, 9);                    // a closed city never zones by itself
    }

    [Fact]
    public void Zoning_changes_the_loaded_city_in_the_game_and_a_closed_city_in_the_estimate()
    {
        var play = PlaySessionTests.Start("corridor");
        play.Load("ironvale");
        var game = play.Game.Running!;
        var zoned = game.ZonedHomes; var homes = game.Housing; var space = game.ZonedLand(ZoneType.Industrial, play.Settings);
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", HomesPercent = 50, IndustryPercent = 20 });
        Assert.Equal(1.5 * zoned, game.ZonedHomes, 6);
        Assert.Equal(homes, game.Housing, 9);                      // zoning builds nothing by itself
        Assert.Equal(1.2 * space, game.ZonedLand(ZoneType.Industrial, play.Settings), 6);   // industrial land (step 9d)

        var save = play.Game.Saves["carford"].City.ZonedHomes;
        var estimate = play.Storage.ReadEstimate("carford")!.ZonedHomes;
        play.Apply(new RegionChange { Good = "Steel", CityId = "carford", HomesPercent = 100 });
        Assert.Equal(2 * estimate, play.Storage.ReadEstimate("carford")!.ZonedHomes, 6);
        Assert.Equal(save, play.Game.Saves["carford"].City.ZonedHomes, 9);   // the save is untouched

        // With land zoned and jobs open, the loaded city builds homes and grows.
        foreach (var g in game.People.Values) g.LocalJobsPerPerson += 500 / g.Population;
        var people = game.TotalPopulation();
        play.Play(60);
        Assert.True(game.Housing > homes && game.TotalPopulation() > people, $"homes {homes} -> {game.Housing}, people {people} -> {game.TotalPopulation()}");
        Assert.True(game.Housing <= game.ZonedHomes + 1e-6);
    }

    [Fact]
    public void Population_homes_and_zoned_land_come_from_the_snapshot_when_reported()
    {
        var p = RegionDefaults.Parameters();
        var city = new SyntheticCity("x").Gate("oc-road", TransportMode.Road).Resource("Steel", 600, 500, 900, 3);
        var model = CityModel.FromSnapshot(WithPeople(city.Capture(), p, 12000, homes: 12500, zoned: 20000), p);
        Assert.Equal(12000, model.TotalPopulation(), 6);
        Assert.Equal(6000, model.People["basic"].Population, 6);   // split like the default populations (3:2:1)
        Assert.Equal(12500, model.Housing, 9);
        Assert.Equal(20000, model.ZonedHomes, 9);
        var defaults = CityModel.FromSnapshot(WithPeople(city.Capture(), p, 12000), p);
        Assert.Equal(12000 * p.People.InitialHousingRatio, defaults.Housing, 6);
        Assert.Equal(defaults.Housing * p.People.ZonedHousingRatio, defaults.ZonedHomes, 6);
        // Jobs not reported: local jobs (step 9d: city services per home, shops, and other local jobs to make up the rest)
        // make up the employment rate with the industry's jobs, at least MinLocalJobShare.
        var basic = defaults.People["basic"];
        Assert.Equal(0.3 * defaults.Housing * 0.5, basic.ServiceJobs, 9);              // basic people are half the defaults
        Assert.Equal(0.045 * defaults.Output(RegionDefaults.Services), basic.ShopJobs, 9);
        Assert.Equal(Math.Max(p.People.MinLocalJobShare, (0.95 * 6000 - 600 * 1.2) / 6000) - (basic.ServiceJobs + basic.ShopJobs) / 6000,
                     basic.LocalJobsPerPerson, 9);
        Assert.Equal(0.95 * 6000, basic.Jobs, 6);
        // Reported jobs: other local jobs are what the industries, shops and city services do not account for.
        var reported = WithPeople(city.Capture(), p, 12000);
        reported.People.Single(g => g.GroupId == "basic").Jobs = 5000;
        Assert.Equal((5000 - 600 * 1.2 - basic.ServiceJobs - basic.ShopJobs) / 6000, CityModel.FromSnapshot(reported, p).People["basic"].LocalJobsPerPerson, 9);
        // The estimate keeps them through a save: reported again and rebuilt, nothing changes.
        var again = CityModel.FromSnapshot(model.ToSnapshot(WithPeople(city.Capture(), p, 12000), 2, 1), p);
        Assert.Equal(model.ZonedHomes, again.ZonedHomes, 9);
        Assert.Equal(model.People["basic"].LocalJobsPerPerson, again.People["basic"].LocalJobsPerPerson, 9);
    }

    [Fact]
    public void Sandbox_cities_can_set_their_population_homes_and_zoned_land()
    {
        var model = Playground.Playground.Empty();
        model.Cities.Add(new Playground.PlaygroundCity { Id = "a", Name = "A", Population = 20000 });
        model.Cities.Add(new Playground.PlaygroundCity { Id = "b", Name = "B", X = 50, Homes = 9000, ZonedHomes = 9500 });
        model.Cities.Add(new Playground.PlaygroundCity { Id = "c", Name = "C", X = 100 });
        model.Links.Add(new Playground.PlaygroundLink { Id = "l", A = "a", B = "b", Mode = TransportMode.Road, DistanceKm = 50 });
        var start = Playground.Playground.Play(new Playground.PlayRequest { Action = "start", Model = model });
        Assert.Empty(start.Errors);
        var estimates = start.World!.Mod;
        Assert.Equal(20000, estimates.ReadEstimate("a")!.TotalPopulation(), 6);
        Assert.Equal(20000 * 1.05, estimates.ReadEstimate("a")!.Housing, 6);
        Assert.Equal(6000, estimates.ReadEstimate("b")!.TotalPopulation(), 6);   // the groups' defaults
        Assert.Equal(9000, estimates.ReadEstimate("b")!.Housing, 6);
        Assert.Equal(9500, estimates.ReadEstimate("b")!.ZonedHomes, 6);
        Assert.Equal(6000, estimates.ReadEstimate("c")!.TotalPopulation(), 6);
        Assert.Equal(6300 * 1.2, estimates.ReadEstimate("c")!.ZonedHomes, 6);

        model.Cities[0].Population = -5;
        Assert.Contains(Playground.Playground.Problems(model), p => p.Contains("population"));
    }

    [Fact]
    public void An_understaffed_industry_makes_at_most_its_staffed_share_of_capacity()
    {
        var p = RegionDefaults.Parameters();
        // 10000 a day of steel needs 12000 basic workers; the town has 3000.
        var city = CityModel.FromSnapshot(WithPeople(new SyntheticCity("x").Gate("oc-road", TransportMode.Road)
            .Resource("Steel", 10000, 100, 10000, 33).Capture(), p, 6000), p);
        var mill = city.Industries.Values.Single(i => i.Good == "Steel");
        var share = GoodsDynamics.StaffedShare(city, p, mill);
        // basic: 3000 people for their local jobs (at least 0.4 x 3000: since step 9d city services, shops at what they
        // sell, and other local jobs) + 1.2 x 10000 mill jobs.
        var b = city.People["basic"];
        Assert.True(Local(b) >= 0.4 * 3000 - 1e-9);
        Assert.Equal(3000 / (Local(b) + 12000), share, 9);
        for (var i = 0; i < 60; i++) GoodsDynamics.Step(city, p, _ => 128, _ => 100);
        // Output follows its target gradually (Economy.Adjustment), so it settles onto the cap from above. (The shops are
        // understaffed too and sell less, so the share rises a little: step 9d.)
        share = GoodsDynamics.StaffedShare(city, p, mill);
        Assert.True(mill.Output <= mill.Capacity * share * (1 + 1e-6), $"{mill.Output} > {mill.Capacity} x {share}");
        Assert.True(mill.Output > 0.95 * mill.Capacity * share, "it settles at what it can staff, not lower");

        // Commuters coming in staff it too.
        foreach (var g in city.People.Values) g.CommutersIn = 1000;
        Assert.True(GoodsDynamics.StaffedShare(city, p, mill) > share);
        // An ordinary city is not held back: it could not staff its spare capacity too, but it can staff what it makes.
        var small = CityModel.FromSnapshot(WithPeople(new SyntheticCity("y").Gate("oc-road", TransportMode.Road)
            .Resource("Steel", 600, 500, 900, 3).Capture(), p, 6000), p);
        var plant = small.Industries.Values.Single(i => i.Good == "Steel");
        Assert.True(plant.Capacity * GoodsDynamics.StaffedShare(small, p, plant) > 1.3 * plant.Output);
    }

    /// <summary>
    /// The user's example: a big city with a steel mill that needs ore, and a small town nearby with an ore mine, a
    /// small mill, few people and little zoned land.
    /// </summary>
    private static RegionSimulation OreTown(bool zoneMore)
    {
        var p = RegionDefaults.Chains();
        p.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        var s = new RegionScenario("ore", "big steel city and small ore town");
        s.Manifest.Parameters = p;
        s.City("big", "Big City").City("ore", "Ore Town");
        s.Publish(WithPeople(new SyntheticCity("big").Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail)
            .Resource("Steel", 2700, 2500, 3000, 10).Resource("Ore", 0, 5400, null, 0).Capture(), p, 30000));
        s.Publish(WithPeople(new SyntheticCity("ore").Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail)
            .Resource("Ore", 4500, 1200, 5000, 10).Resource("Steel", 500, 600, 600, 2).Capture(), p, 6000, zoned: zoneMore ? 30000 : null));
        s.Link("l1", "big", "oc-rail", "ore", "oc-rail", TransportMode.Rail, 80);     // too far to commute
        s.WorldGateway("big", "oc-road", TransportMode.Road, 150);
        var sim = RegionSimulation.From(s);
        if (zoneMore)
        {
            // Four times the land for its mine and mill (step 9d: extraction and industrial zones).
            var town = sim.City("ore");
            foreach (var z in new[] { ZoneType.Extraction, ZoneType.Industrial })
                town.Zoned.Set(z, 4 * town.BuiltLand(z, p) * p.Economy.InitialSpaceRatio);
        }
        return sim;
    }

    [Fact]
    public void A_small_ore_town_cannot_staff_or_house_more_factories_so_the_big_mill_keeps_its_output()
    {
        var sim = OreTown(zoneMore: false);
        var big = sim.Industry("big"); var town = sim.City("ore");
        var (companies, output) = (big.Companies, big.Output);
        sim.Run(360);
        _out.WriteLine($"big mill: {companies:F1} companies -> {big.Companies:F1}, output {output:F0} -> {big.Output:F0}; ore town: "
                       + $"{town.TotalPopulation():F0} people in {town.Housing:F0} homes (zoned {town.ZonedHomes:F0}); its mill {sim.Industry("ore").Companies:F1} companies, mine {sim.Industry("ore", "Ore").Companies:F1}");
        Assert.True(big.Companies >= 0.8 * companies && big.Output >= 0.8 * output, "the big city's mill keeps most of its output");
        Assert.True(town.Housing <= town.ZonedHomes + 1e-6);
        foreach (var ind in town.Industries.Values)
            Assert.True(ind.Output <= ind.Capacity * GoodsDynamics.StaffedShare(town, sim.Settings, ind) + ind.Capacity * sim.Settings.Economy.MaxOutputStep);
    }

    [Fact]
    public void When_the_ore_town_zones_more_it_grows_and_people_move_in_from_the_big_city()
    {
        var quiet = OreTown(zoneMore: false); quiet.Run(360);
        var zoned = OreTown(zoneMore: true); zoned.Run(360);
        var town = zoned.City("ore");
        _out.WriteLine($"ore town {quiet.City("ore").TotalPopulation():F0} people (as zoned) vs {town.TotalPopulation():F0} (zoned more); "
                       + $"companies {quiet.City("ore").Industries.Values.Sum(i => i.Companies):F1} vs {town.Industries.Values.Sum(i => i.Companies):F1}; "
                       + $"arrivals from the big city {town.InternalArrivals:F0}, big city departures {zoned.City("big").InternalDepartures:F0}");
        Assert.True(town.TotalPopulation() > quiet.City("ore").TotalPopulation() * 1.05);
        // Companies open only where idle workers can staff them, and newcomers fill open jobs first: within a year the
        // town keeps its companies (12.7 vs 12.9 since movers leave their local jobs behind) rather than adding many.
        Assert.True(town.Industries.Values.Sum(i => i.Companies) > 0.95 * quiet.City("ore").Industries.Values.Sum(i => i.Companies));
        Assert.True(town.InternalArrivals > 0 && zoned.City("big").InternalDepartures > 0, "people move in from the big city");
    }

    /// <summary>
    /// A city the player never touches is not emptied by a neighbour that grows. Big city (30,000, steel mill), mine town
    /// (8,000, ore mine and a small mill) and a buyer city (10,000, no industry), all linked. The mine town is loaded and its
    /// zoned land tripled for 300 days. Before the fix the buyer, at its usual 5% unemployment, lost 44% of its people:
    /// movers took their shop jobs with them, so it never ran out of unemployed to send. Now movers leave their local jobs
    /// behind, and moves into the loaded city count against MaxDepartureShare.
    /// </summary>
    [Fact]
    public void A_growing_city_does_not_drain_a_neighbour_at_normal_unemployment()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
        model.Cities.Clear(); model.Links.Clear();
        Playground.PlaygroundCity City(string id, double people, double? gateway, params (string Good, double Output, double Use)[] goods)
        {
            var c = new Playground.PlaygroundCity { Id = id, Name = id, Population = people, WorldGatewayKm = gateway };
            foreach (var g in goods) c.Goods[g.Good] = new Playground.PlaygroundGood { Output = g.Output, InputUse = g.Use, Capacity = g.Output > 0 ? g.Output : null };
            return c;
        }
        model.Cities.Add(City("big", 30000, 100, ("Steel", 2000, 500), ("Ore", 0, 4000)));
        model.Cities.Add(City("town", 8000, null, ("Ore", 3000, 0), ("Steel", 300, 0)));
        model.Cities.Add(City("buyer", 10000, null, ("Steel", 0, 1500)));
        foreach (var (id, a, b, km) in new[] { ("l1", "big", "town", 120.0), ("l2", "big", "buyer", 60.0), ("l3", "town", "buyer", 60.0) })
            model.Links.Add(new Playground.PlaygroundLink { Id = id, A = a, B = b, Mode = TransportMode.Road, DistanceKm = km });
        Playground.PlayResponse Act(Playground.PlayRequest r) { var x = Playground.Playground.Play(r); Assert.Empty(x.Errors); return x; }
        var w = Act(new Playground.PlayRequest { Action = "start", Model = model }).World;
        double People(Playground.PlayResponse r, string id) =>
            r.Clock!.Loaded == id ? r.World!.Game.Running!.TotalPopulation() : r.World!.Mod.ReadEstimate(id)!.TotalPopulation();
        w = Act(new Playground.PlayRequest { Action = "load", City = "town", World = w }).World;
        // Step 9c: the town grows because new ore mines open there (+100% capacity). Before, it grew because the mod could
        // raise the loaded town's ore export price to the region's scarcity price; the game pays a fixed export price
        // (V-36 false), and in CS2 industry grows for local demand only.
        w = Act(new Playground.PlayRequest { Action = "change", World = w, Change = new RegionChange { Good = "Ore", CityId = "town", CapacityPercent = 100, HomesPercent = 200, IndustryPercent = 200 } }).World;
        var end = Act(new Playground.PlayRequest { Action = "play", Days = 300, World = w });
        _out.WriteLine($"town {People(end, "town"):F0}, big {People(end, "big"):F0}, buyer {People(end, "buyer"):F0}");
        Assert.True(People(end, "town") > 8000 * 1.1, "the zoned town grows");
        Assert.True(People(end, "buyer") > 10000 * 0.9, $"the buyer kept {People(end, "buyer"):F0} of 10000");
        Assert.True(People(end, "big") > 30000 * 0.9);
    }

    [Fact]
    public void Population_runs_are_deterministic()
    {
        string Run()
        {
            var sim = OreTown(zoneMore: true);
            sim.Run(120);
            var steel = SteelTown(); steel.Run(120);
            return string.Join("|", sim.Cities.Values.Concat(steel.Cities.Values)
                .Select(c => $"{c.TotalPopulation():R}:{c.Housing:R}:{string.Join(",", c.Industries.Values.Select(i => i.Output.ToString("R")))}"));
        }
        Assert.Equal(Run(), Run());
    }
}
