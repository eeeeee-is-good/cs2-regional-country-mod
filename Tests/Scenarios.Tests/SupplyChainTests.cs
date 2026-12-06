using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 8: supply chains, and output that follows what a producer can sell. "chains" (since step 9c): Greenfield grows
/// grain, Millbrook makes food from it (1 grain a unit), Ironvale mines ore and makes steel from it (2 ore a unit),
/// Petrolia makes plastics from oil, Carford, the port, makes cars from steel and plastics. Step 9c tests: FinishedGoodsTests.
/// </summary>
public class SupplyChainTests
{
    private static RegionSimulation Sim(string scenario, Action<RegionScenario>? setup = null, bool people = false)
    {
        var s = Scenarios.Build(scenario);
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        setup?.Invoke(s);
        var sim = RegionSimulation.From(s);
        if (people) sim.AttachPeople();
        return sim;
    }

    [Fact]
    public void An_industry_s_inputs_are_part_of_what_its_city_uses()
    {
        var sim = Sim("chains");
        var millbrook = sim.City("millbrook");
        Assert.Equal(2700, millbrook.Uses["Grain"].ChainUse, 9);                  // 2700 food a day needs 2700 grain
        Assert.Equal(2700, millbrook.Use("Grain"), 9);                             // as reported
        Assert.Equal(1200, sim.City("ironvale").Uses["Ore"].ChainUse, 9);          // 600 steel x 2 ore
        var carford = sim.City("carford");
        Assert.Equal(540, carford.Uses["Steel"].ChainUse, 9);                      // 270 cars x 2 steel
        Assert.Equal(40, carford.Uses["Steel"].BusinessUse, 9);                    // the rest of the 580 reported: building
        Assert.Equal(270, carford.Uses["Plastics"].ChainUse, 9);                   // 270 cars x 1 plastics
        sim.Run(1);
        var published = sim.Scenario.LatestSnapshots.Single(c => c.CityId == "millbrook").Resources.Single(r => r.ResourceId == "Grain");
        Assert.Equal(sim.City("millbrook").Use("Grain"), published.InputUsePerGameDay!.Value, 9);
    }

    [Fact]
    public void A_dearer_input_spreads_down_the_chain()
    {
        // The ore mine loses most of its companies and the world's ore triples: Ironvale's steel mill pays far more for
        // ore, makes less steel, and steel gets dearer for Carford.
        (double SteelOutput, double CarfordSteelPrice) Run(bool shock)
        {
            var sim = Sim("chains");
            sim.Run(5);
            if (shock)
            {
                var mine = sim.Industry("ironvale", "Ore");
                mine.Companies *= 0.3; mine.BaseOutput *= 0.3;
                // Since step 9d an extractor reopens whenever a lot is free (as in CS2): the lost mines' lots are
                // dezoned too, so the shock lasts.
                sim.City("ironvale").Zoned.Extraction = mine.Companies;
                sim.Settings.Goods.Single(g => g.Id == "Ore").WorldPrice *= 3;
            }
            sim.Run(60);
            return (sim.City("ironvale").Output("Steel"), sim.History[^1].Of("carford", "Steel").BuyApplied!.Value);
        }
        var calm = Run(false);
        var shocked = Run(true);
        Assert.True(shocked.SteelOutput < 0.6 * calm.SteelOutput, $"steel {calm.SteelOutput} -> {shocked.SteelOutput}");
        Assert.True(shocked.CarfordSteelPrice > calm.CarfordSteelPrice + 2, $"Carford pays {calm.CarfordSteelPrice} -> {shocked.CarfordSteelPrice}");
    }

    [Fact]
    public void A_producer_that_loses_its_buyers_exports_at_the_world_s_fixed_price()
    {
        // Corridor: the world's steel price falls 40%, so Carford imports instead of buying from Ironvale.
        // Changed in step 9c. Before, exporting did not pay for Ironvale (76.8 minus 50 freight to the port is far below
        // its usual 100), so it was capped at what its own city used plus a little headroom, and idle companies closed.
        // In CS2 the world buys every export at the good's fixed price, with no freight taken off (step 10 reading). So
        // Ironvale, which reaches Carford's port, exports its surplus at steel's export price: by default its producer
        // price, 100, so it keeps making what it made. With a lower export price (here 40) its selling price is the
        // average over what it sells (its own city's use at 100, the rest at 40): it earns less per unit and makes less
        // through its margin, but is not capped: it still makes more than its city uses.
        (double Before, double After, double Sell, double Use) Run(double? exportPrice)
        {
            // Regional orders off (economy.regionalOrdersCount): growth for Carford's orders is not what this is about.
            var sim = Sim("corridor", s => { s.Manifest.Parameters.Economy.ExitUtilisation = 0.7; s.Manifest.Parameters.Economy.RegionalOrdersCount = false; }, people: true);
            sim.Run(5);
            var before = sim.City("ironvale").Output("Steel");
            var steel = sim.Settings.Goods.Single(g => g.Id == "Steel");
            steel.WorldPrice *= 0.6;
            steel.ExportPrice = exportPrice;
            Assert.Equal(exportPrice ?? 100, new LandedCostEngine().WorldExportPrice(sim.Scenario.ToState(), "ironvale", "Steel")!.Value, 9);
            sim.Run(120);
            return (before, sim.City("ironvale").Output("Steel"), sim.History[^1].Of("ironvale").SellApplied!.Value, sim.City("ironvale").Use("Steel"));
        }
        var usual = Run(null);
        Assert.Equal(100, usual.Sell, 6);
        Assert.True(usual.After >= 0.99 * usual.Before && usual.After <= 1.01 * usual.Before, $"{usual.Before} -> {usual.After}");
        var cheap = Run(40);
        Assert.InRange(cheap.Sell, 40 + 1, 100 - 1);                        // between the export price and its usual price
        Assert.True(cheap.After < 0.95 * cheap.Before, $"output {cheap.Before} -> {cheap.After}");
        Assert.True(cheap.After > cheap.Use * 1.2, $"it still exports: makes {cheap.After}, uses {cheap.Use}");
    }

    [Fact]
    public void A_surplus_sells_at_the_average_of_the_region_s_price_and_the_export_price()
    {
        // Corridor with no steel buyer but Ironvale itself (Carford imports from the world, 76.8 + 12 = 88.8 beats
        // Ironvale's 138): of its 1000 a day, its city uses 700 at 100 and 300 are exported at 40.
        var s = Scenarios.Build("corridor");
        var steel = s.Manifest.Parameters.Goods.Single(g => g.Id == "Steel");
        steel.WorldPrice = 76.8; steel.ExportPrice = 40;
        var signals = SignalPlanner.Step(null, s.ToState(), new LandedCostEngine());
        Assert.Equal((700 * 100 + 300 * 40) / 1000.0, signals.Signals.Single(x => x.CityId == "ironvale" && x.ResourceId == "Steel").Sell.Target!.Value, 9);
        // Lonepeak cannot reach any world connection: it cannot export, so its target is its usual price (and it is capped
        // at what it can sell instead).
        Assert.Null(new LandedCostEngine().WorldExportPrice(s.ToState(), "lonepeak", "Steel"));
        Assert.Equal(100, signals.Signals.Single(x => x.CityId == "lonepeak" && x.ResourceId == "Steel").Sell.Target!.Value, 9);
    }

    [Fact]
    public void A_producer_with_no_way_to_export_makes_only_what_it_can_sell()
    {
        // Corridor: Lonepeak makes 5000 steel a day, uses 100, and has no link to anyone: no buyers and no port.
        var sim = Sim("corridor");
        sim.Run(80);
        var lonepeak = sim.City("lonepeak");
        Assert.InRange(lonepeak.Output("Steel"), 0, lonepeak.Use("Steel") * (1 + sim.Settings.Economy.SalesHeadroom) + 1);
    }

    [Fact]
    public void The_world_pays_its_fixed_price_wherever_the_exporter_is()
    {
        // Changed in step 9c: the world used to pay its price minus freight to the port (Millbrook's food fetched 65 near
        // the port). In CS2 it pays the good's fixed price with no freight taken off, so every city that can reach the
        // port gets the same: the export price, by default the producer price.
        var sim = Sim("chains", s =>
        {
            var food = s.LatestSnapshots.Single(c => c.CityId == "millbrook").Resources.Single(r => r.ResourceId == "Food");
            food.RealizedOutputPerGameDay = 4000; food.CapacityEstimatePerGameDay = 5000;    // far more than the region eats
        });
        var engine = new LandedCostEngine();
        var state = sim.Scenario.ToState();
        foreach (var city in new[] { "carford", "millbrook", "greenfield", "petrolia" })
            Assert.Equal(60, engine.WorldExportPrice(state, city, "Food")!.Value, 9);
        sim.Run(1);
        Assert.Equal(60, sim.History[^1].Of("millbrook", "Food").SellTarget!.Value, 9);   // its surplus sells at the usual price
        sim.Settings.Goods.Single(g => g.Id == "Food").ExportPrice = 30;                   // a world glut: exports fetch 30
        sim.Run(1);
        Assert.InRange(sim.History[^1].Of("millbrook", "Food").SellTarget!.Value, 31, 59);
    }

    [Fact]
    public void Regional_sales_add_up_to_what_buyers_need()
    {
        var state = Sim("chains").Scenario.ToState();
        var traffic = new LandedCostEngine().Traffic(state);
        var needs = state.Snapshots.Sum(s => s.Resources.Where(r => r.ResourceId == "Food").Sum(r => DemandRule.Deficit(r) ?? 0));
        var fromWorld = state.Manifest.Cities.Sum(c => traffic.SourcesOf(c.CityId, "Food").Where(x => x.FromCityId == null).Sum(x => x.Share)
            * (state.Snapshots.Single(s => s.CityId == c.CityId).Resources.FirstOrDefault(r => r.ResourceId == "Food") is { } o ? DemandRule.Deficit(o) ?? 0 : 0));
        Assert.Equal(needs, state.Manifest.Cities.Sum(c => traffic.SalesOf(c.CityId, "Food")) + fromWorld, 6);
    }
}
