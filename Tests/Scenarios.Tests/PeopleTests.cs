using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Phase 4 controlled tests (docs/archive/ECONOMIC_MODEL_PLAN.md §7): jobs, commuting, migration, business entry and exit,
/// and spending, as aggregate groups in the synthetic simulator. Pass criteria are fixed before running.
/// Corridor: Ironvale -rail 300 km- Midway -road 60 km- Carford; Lonepeak is isolated.
/// </summary>
public class PeopleTests
{
    private static RegionSimulation Sim(string scenario, Action<RegionScenario>? setup = null)
    {
        var s = Scenarios.Build(scenario);
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        setup?.Invoke(s);
        var sim = RegionSimulation.From(s);
        sim.AttachPeople();
        return sim;
    }

    /// <summary>Invariants that must hold after every period of every people test.</summary>
    private static void AssertLedger(RegionSimulation sim, double initialTotal)
    {
        var people = sim.Cities.Values.ToList();
        foreach (var p in people)
        {
            Assert.All(p.People.Values, g => Assert.True(g.Population >= -1e-9, $"{p.CityId}: negative population"));
            Assert.True(p.TotalPopulation() <= p.Housing + 1e-6, $"{p.CityId}: {p.TotalPopulation()} people in {p.Housing} homes");
            Assert.All(p.People.Values, g => Assert.True(g.Unemployed >= -1e-9));
            Assert.All(p.People.Values, g => Assert.True(g.Vacancies >= -1e-9));
        }
        // Moves between cities cancel; the region changes only through flows to and from abroad.
        static void Close(double expected, double actual) =>
            Assert.True(Math.Abs(expected - actual) <= 1e-6 * Math.Max(1, Math.Abs(expected)), $"expected {expected}, got {actual}");
        Close(people.Sum(p => p.InternalArrivals), people.Sum(p => p.InternalDepartures));
        var international = people.Sum(p => p.InternationalArrivals - p.InternationalDepartures);
        Close(initialTotal + international, people.Sum(p => p.TotalPopulation()));
    }

    private static double Total(RegionSimulation sim) => sim.Cities.Values.Sum(p => p.TotalPopulation());

    [Fact]
    public void Unemployment_shock_moves_people_along_links_only()
    {
        var sim = Sim("corridor");
        var start = Total(sim);
        sim.Run(10);
        var ironvale = sim.City("ironvale");
        var before = ironvale.UnemploymentRate();
        var consumerBefore = sim.City("ironvale").Uses["Steel"].HouseholdBaseUse;

        var mill = sim.Industry("ironvale");                             // the mill halves: jobs go
        mill.Companies *= 0.5; mill.BaseOutput *= 0.5; sim.City("ironvale").Zoned.Industrial *= 0.5;
        sim.Run(1);
        Assert.True(ironvale.UnemploymentRate() > before + 0.02, $"unemployment {before} -> {ironvale.UnemploymentRate()}");
        Assert.True(sim.City("ironvale").Uses["Steel"].HouseholdBaseUse < consumerBefore); // less income, less spending

        for (var i = 0; i < 30; i++) { sim.Run(1); AssertLedger(sim, start); }
        Assert.True(ironvale.InternalDepartures > 0);
        Assert.True(sim.City("midway").InternalArrivals > 0);           // directly linked to Ironvale
        Assert.Equal(0, sim.City("lonepeak").InternalArrivals);         // isolated: nobody can move there
        Assert.Equal(0, sim.City("lonepeak").InternalDepartures);
    }

    [Fact]
    public void Commuting_needs_a_short_link_and_moves_nobody()
    {
        var sim = Sim("corridor");
        var carford = sim.City("carford");
        foreach (var g in carford.People.Values) g.LocalJobsPerPerson += 200 / g.Population;     // a new business park in Carford
        var midwayPopulation = sim.City("midway").TotalPopulation();
        sim.Run(1);
        Assert.True(carford.CommutersIn > 0);                              // Midway is 60 km away: workers commute
        Assert.Equal(carford.CommutersIn, sim.City("midway").CommutersOut, 9);
        Assert.Equal(0, sim.City("ironvale").CommutersOut);              // 300 km: too far to commute
        Assert.True(sim.City("midway").TotalPopulation() >= midwayPopulation - sim.City("midway").InternalDepartures - 1e-9);
    }

    [Fact]
    public void With_regional_orders_off_a_neighbour_s_shortage_attracts_no_investment()
    {
        // Changed in step 9d. Before, Ironvale's mill grew when Carford's demand overloaded it (it sold at 106): investment
        // followed the selling price. In CS2 (1.7.0f1) industry grows for local demand only (IndustrialDemandSystem), so
        // with economy.regionalOrdersCount off a neighbour's shortage leaves it as it is: Ironvale itself uses 700 of its
        // 1200 a day.
        var sim = Sim("G03", s => s.Manifest.Parameters.Economy.RegionalOrdersCount = false);   // Ironvale overloaded: sells at 106
        var mill = sim.Industry("ironvale");
        var startCapacity = mill.Capacity;
        sim.Run(60);
        Assert.True(mill.Capacity <= startCapacity + 1e-9);
        Assert.True(sim.City("ironvale").Demand.Industrial <= 0);
        Assert.True(sim.History[^1].Of("carford").BuyApplied > 130);       // the shortage stays

        // When Ironvale itself needs more steel (its use rises to 1100 of 1200), the mill grows, into free industrial land.
        sim = Sim("G03");
        mill = sim.Industry("ironvale");
        sim.City("ironvale").Uses["Steel"].BusinessUse += 400;
        sim.Run(60);
        Assert.True(mill.Capacity > startCapacity, $"capacity {startCapacity} -> {mill.Capacity}");
        var ironvale = sim.City("ironvale");
        Assert.True(ironvale.BuiltLand(ZoneType.Industrial, sim.Settings) <= ironvale.ZonedLand(ZoneType.Industrial, sim.Settings) + 1e-9);
    }

    [Fact]
    public void A_closed_city_s_industry_grows_for_its_neighbours_orders()
    {
        // The default (economy.regionalOrdersCount): Carford's orders count as demand for Ironvale's mill, so a shortage
        // next door makes Ironvale grow, into its free industrial land, and the shortage eases.
        var sim = Sim("G03");
        var mill = sim.Industry("ironvale");
        var startCapacity = mill.Capacity;
        sim.Run(60);
        Assert.True(mill.Capacity > startCapacity, $"capacity {startCapacity} -> {mill.Capacity}");
        var ironvale = sim.City("ironvale");
        Assert.True(ironvale.BuiltLand(ZoneType.Industrial, sim.Settings) <= ironvale.ZonedLand(ZoneType.Industrial, sim.Settings) + 1e-9);
    }

    [Fact]
    public void No_idle_workers_means_no_new_capacity()
    {
        var sim = Sim("G03");
        // Everyone employed: local jobs take everyone the industries do not (so the mill can staff only a little more
        // output, and no worker is idle to staff new companies).
        foreach (var c in sim.Cities.Values)
            foreach (var g in c.People.Values)
                g.LocalJobsPerPerson = Math.Max(0, 1 - c.Industries.Values.Sum(i => i.Output * Regions.Mod.PeopleDynamics.JobsPerUnit(sim.Settings, i.IndustryId, g.GroupId)) / g.Population);
        var mill = sim.Industry("ironvale");
        var startCapacity = mill.Capacity;
        sim.Run(20);
        Assert.Equal(startCapacity, mill.Capacity, 9);
        Assert.Equal(140, sim.History[^1].Of("carford").BuyApplied!.Value, 6); // the shortage stays
    }

    [Fact]
    public void Idle_capacity_closes_gradually_and_never_below_output()
    {
        var sim = Sim("G03", s => s.LatestSnapshots.Single(p => p.CityId == "ironvale").Resources[0].CapacityEstimatePerGameDay = 3000);
        var mill = sim.Industry("ironvale");
        var capacities = new List<double>();
        for (var i = 0; i < 40; i++) { sim.Run(1); capacities.Add(mill.Capacity); Assert.True(mill.Capacity >= mill.Output - 1e-9); }
        Assert.True(capacities[^1] < 3000);
        Assert.True(capacities.Zip(capacities.Skip(1)).All(x => x.Second <= x.First + 1e-9)); // only shrinks
        Assert.True(capacities.Zip(capacities.Skip(1)).All(x => x.First - x.Second <= 0.03 * x.First + 1e-9)); // at most 3% a period
    }

    [Fact]
    public void Frozen_city_takes_no_part()
    {
        var sim = Sim("corridor");
        sim.Frozen.Add("midway");
        var midway = sim.City("midway");
        var population = midway.People.Values.Select(g => g.Population).ToArray();
        var mill = sim.Industry("ironvale");
        mill.Companies *= 0.5; mill.BaseOutput *= 0.5; sim.City("ironvale").Zoned.Industrial *= 0.5;
        sim.Run(20);
        Assert.Equal(population, midway.People.Values.Select(g => g.Population).ToArray());                       // nobody arrives in or leaves an unloaded city
        Assert.Equal(0, midway.InternalArrivals);
        Assert.Equal(0, sim.City("ironvale").InternalDepartures);        // its only link leads to the unloaded city
    }

    [Fact]
    public void People_simulation_is_deterministic()
    {
        string Run()
        {
            var sim = Sim("corridor");
            sim.Run(30);
            return string.Join("|", sim.Cities.Values.Select(p => string.Join(",", p.People.Values.Select(g => g.Population.ToString("R")))))
                + string.Join("|", sim.History[^1].Cities.Select(c => $"{c.BuyApplied:R}:{c.Capacity:R}"));
        }
        Assert.Equal(Run(), Run());
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 100).Select(i => new object[] { i });

    /// <summary>Runaway feedback check with people on: bounded, ledger consistent, oscillations never grow.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void Random_regions_with_people_stay_bounded(int seed)
    {
        var region = RandomRegions.Build(seed);
        region.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        var sim = RegionSimulation.From(region);
        sim.AttachPeople();
        var start = Total(sim);
        for (var i = 0; i < 60; i++) { sim.Run(1); AssertLedger(sim, start); }

        foreach (var (city, g) in sim.Cities.Values.SelectMany(c => c.Industries.Values.Select(i => (c.CityId, i))))
        {
            var c = sim.City(city);
            var zone = Regions.Mod.CityModel.ZoneOf(sim.Settings, g.IndustryId);
            Assert.True(g.Companies >= 0 && c.BuiltLand(zone, sim.Settings) <= c.ZonedLand(zone, sim.Settings) + 1e-6,
                        $"seed {seed}: {c.BuiltLand(zone, sim.Settings)} companies on land zoned for {c.ZonedLand(zone, sim.Settings)}");
            var series = sim.History.Select(r => r.Of(city, g.Good).BuyApplied ?? double.NaN).Where(double.IsFinite).ToArray();
            if (series.Length < 60) continue;
            double Amp(int from, int to) => series[from..to].Max() - series[from..to].Min();
            // In the last window, a steady move from one level to another is not an oscillation: its net move is taken
            // off. (Seed 38, since step 9c: from period 52 c1, which can now export, grows into c0's supplier and c0's
            // price falls 2 a period from 167.9 toward 130, a one-way move inside the last window.)
            double Swing(int from, int to) => Amp(from, to) - Math.Abs(series[to - 1] - series[from]);
            var noise = 0.002 * series.Average(); // swings under 0.2% of the price level are not a runaway
            Assert.True(Swing(45, 60) <= Amp(30, 45) + noise, $"seed {seed} {city}: oscillation grew from {Amp(30, 45)} to {Swing(45, 60)}");
        }
    }
}
