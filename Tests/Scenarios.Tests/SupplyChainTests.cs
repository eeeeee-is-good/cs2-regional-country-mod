using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 8: supply chains, and output that follows what a producer can sell. "chains": Greenfield grows grain, Millbrook
/// makes food from it (1 grain a unit), Ironvale mines ore and makes steel from it (2 ore a unit), Carford is the port.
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
        Assert.Equal(1500, millbrook.Uses["Grain"].ChainUse, 9);                  // 1500 food a day needs 1500 grain
        Assert.Equal(1600, millbrook.Use("Grain"), 9);                             // as reported: the rest is other use
        Assert.Equal(2000, sim.City("ironvale").Uses["Ore"].ChainUse, 9);          // 1000 steel x 2 ore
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
    public void A_producer_that_loses_its_buyers_shrinks()
    {
        // Corridor: the world's steel price falls 40%, so Carford imports instead of buying from Ironvale. Exporting does
        // not pay for Ironvale (76.8 minus 50 freight to the port is far below its usual 100), so it makes only what its
        // own city uses, plus a little headroom, and idle companies close.
        var sim = Sim("corridor", s => s.Manifest.Parameters.Economy.ExitUtilisation = 0.7, people: true);
        sim.Run(5);
        var before = (Output: sim.City("ironvale").Output("Steel"), Companies: sim.Industry("ironvale").Companies);
        sim.Settings.Goods.Single().WorldPrice *= 0.6;
        sim.Run(120);
        var ironvale = sim.City("ironvale");
        Assert.InRange(ironvale.Output("Steel"), 0, ironvale.Use("Steel") * (1 + sim.Settings.Economy.SalesHeadroom) + 1);
        Assert.True(ironvale.Output("Steel") < 0.8 * before.Output, $"output {before.Output} -> {ironvale.Output("Steel")}");
        Assert.True(sim.Industry("ironvale").Companies < before.Companies - 0.3, $"companies {before.Companies} -> {sim.Industry("ironvale").Companies}");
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
    public void Near_the_port_surplus_is_exported_at_what_the_world_pays()
    {
        // Millbrook makes far more food than the region eats. The world pays 80 at Carford; from Millbrook that is 80 minus
        // 8 by road and 7 to the port = 65, more than its usual 60, so it sells its surplus at 65.
        var sim = Sim("chains", s =>
        {
            var food = s.LatestSnapshots.Single(c => c.CityId == "millbrook").Resources.Single(r => r.ResourceId == "Food");
            food.RealizedOutputPerGameDay = 4000; food.CapacityEstimatePerGameDay = 5000;
        });
        var state = sim.Scenario.ToState();
        Assert.Equal(65, new LandedCostEngine().ExportNetback(state, "millbrook", "Food")!.Value, 6);
        sim.Run(1);
        Assert.Equal(65, sim.History[^1].Of("millbrook", "Food").SellTarget!.Value, 6);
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
