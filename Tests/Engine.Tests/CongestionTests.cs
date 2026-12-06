using Regions.Contracts;
using Xunit;

namespace Regions.Engine.Tests;

/// <summary>
/// Step 5: links and world connections get dearer the busier they are (settings: congestion, capacities), and flows and
/// prices are worked out together. Basic region: Carford (city-b) needs 500 steel a day; Ironvale (city-a) spares 300;
/// the world reaches Carford by a 100 km road (128 + 12 freight = 140).
/// </summary>
public class CongestionTests
{
    private static Fixture With(Action<Fixture>? edit = null)
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Parameters.Congestion = new CongestionRule();
        edit?.Invoke(f);
        return f;
    }

    private static TrafficState Traffic(Fixture f) => new LandedCostEngine().Traffic(f.State());

    [Theory]
    [InlineData(0, 1)]
    [InlineData(500, 1.009375)]     // half full: 1 + 0.15 x 0.5^4
    [InlineData(1000, 1.15)]        // full: 15% dearer
    [InlineData(2000, 3.4)]         // twice full: 1 + 0.15 x 16
    [InlineData(5000, 4)]           // never more than 4x
    public void The_curve_is_flat_when_quiet_and_steep_when_full(double flow, double multiplier) =>
        Assert.Equal(multiplier, TrafficSolver.Multiplier(new CongestionRule(), flow, 1000), 9);

    [Fact]
    public void Without_congestion_flows_are_reported_and_nothing_gets_dearer()
    {
        var f = Fixture.GoldenBasic();
        var t = Traffic(f);
        Assert.Equal(500, t.Links["ab-rail-01"].Flow, 9);          // Carford buys its 500 by rail from Ironvale
        Assert.Equal(0, t.Links["ab-road-01"].Flow, 9);
        Assert.All(t.Links.Values, l => Assert.Equal(1, l.Multiplier));
        Assert.Equal(0, f.Quote().From("city-a").Congestion);
        Assert.Equal("city-a", Assert.Single(t.SourcesOf("city-b", "Steel")).FromCityId);
    }

    [Fact]
    public void Imports_through_one_crowded_connection_get_dearer()
    {
        // No regional supply: Carford imports everything through its 100 km road (capacity 1000).
        double WorldPrice(double need) => With(f =>
        {
            f.Manifest.Links.Clear();
            f.Steel("city-b").InputUsePerGameDay = need;
        }).Quote().World().LandedPrice!.Value;

        Assert.Equal(140 + 12 * 0.009375, WorldPrice(500), 6);        // hardly any congestion
        Assert.Equal(140 + 12 * 2.4, WorldPrice(2000), 6);            // twice the capacity: freight x3.4
        Assert.Equal(128 + 12 * 4, WorldPrice(20000), 6);             // never above 4x freight
        Assert.True(WorldPrice(1000) < WorldPrice(1500));
    }

    [Fact]
    public void A_full_road_makes_a_city_buy_from_two_places_at_about_the_same_price()
    {
        // Ironvale has plenty to spare and is 200 km away by road (100 + 22 = 122 when quiet). Carford needs 3000 a day,
        // three times the road's capacity: the road fills until it costs as much as the world (140), and the rest comes
        // from the world.
        var f = With(f =>
        {
            f.RemoveLink("ab-rail-01");
            f.Link("ab-road-01").DistanceKm = 200;
            f.Steel("city-a").RealizedOutputPerGameDay = 10000;
            f.Steel("city-a").CapacityEstimatePerGameDay = 10000;
            f.Steel("city-b").InputUsePerGameDay = 3000;
            f.Manifest.WorldGateways[0].CapacityPerDay = 100000;      // a big port: imports stay cheap
        });
        var t = Traffic(f);
        var sources = t.SourcesOf("city-b", "Steel");
        Assert.Equal(2, sources.Count);
        Assert.All(sources, s => Assert.InRange(s.Share, 0.3, 0.7));
        Assert.Equal(1, sources.Sum(s => s.Share), 9);
        var road = f.Quote().From("city-a");
        Assert.InRange(road.LandedPrice!.Value, 136, 144);             // about the world's 140
        Assert.True(road.Congestion > 10);
        Assert.InRange(t.Links["ab-road-01"].Flow, 1200, 1900);
    }

    [Fact]
    public void Extra_capacity_lowers_prices()
    {
        Fixture Region(double capacity) => With(f =>
        {
            f.RemoveLink("ab-rail-01");
            f.Link("ab-road-01").DistanceKm = 200;
            f.Link("ab-road-01").CapacityPerDay = capacity;
            f.Steel("city-a").RealizedOutputPerGameDay = 10000;
            f.Steel("city-a").CapacityEstimatePerGameDay = 10000;
            f.Steel("city-b").InputUsePerGameDay = 1500;
        });
        double Paid(Fixture f) { var q = f.Quote(); return q.Offers[q.SelectedOfferIndex!.Value].LandedPrice!.Value; }
        var narrow = Paid(Region(600));
        var wide = Paid(Region(2000));
        Assert.True(wide < narrow - 5, $"wider road {wide}, narrow road {narrow}");
        Assert.Equal(122 + 22 * 0.15 * Math.Pow(1500.0 / 2000, 4), wide, 6);
    }

    [Fact]
    public void Price_parts_add_up_with_congestion()
    {
        var f = With(f => f.Steel("city-b").InputUsePerGameDay = 2500);
        foreach (var o in f.Quote().Offers.Where(o => o.Eligible))
            Assert.Equal(o.LandedPrice!.Value, o.ProducerPrice!.Value + o.ScarcityPremium!.Value + o.Freight!.Value + o.Congestion!.Value + o.Tariff!.Value, 9);
    }

    [Fact]
    public void Solving_is_deterministic_and_reused_for_every_quote_on_a_state()
    {
        var f = With(f => f.Steel("city-b").InputUsePerGameDay = 2500);
        var engine = new LandedCostEngine();
        var state = f.State();
        Assert.Same(engine.Traffic(state), engine.Traffic(state));
        Assert.Equal(Q.Bytes(engine.Quote(state, new QuoteRequest { DestCityId = "city-b", ResourceId = "Steel" })),
                     Q.Bytes(new LandedCostEngine().Quote(f.State(), new QuoteRequest { DestCityId = "city-b", ResourceId = "Steel" })));
    }

    [Fact]
    public void Bad_capacities_and_rules_are_reported()
    {
        var f = With(f =>
        {
            f.Link("ab-road-01").CapacityPerDay = -1;
            f.Manifest.WorldGateways[0].CapacityPerDay = double.NaN;
            f.Cost(TransportMode.Rail).CapacityPerDay = double.PositiveInfinity;
            f.Manifest.Parameters.Congestion!.MaxMultiplier = 0.5;
        });
        var problems = Assert.Throws<RegionStateException>(() => f.Quote()).Problems;
        Assert.Contains(problems, p => p.Contains("links[ab-road-01]: capacityPerDay"));
        Assert.Contains(problems, p => p.Contains("worldGateways[city-b/oc-road-south-01]: capacityPerDay"));
        Assert.Contains(problems, p => p.Contains("modeCosts[Rail]: capacityPerDay"));
        Assert.Contains(problems, p => p.Contains("congestion.maxMultiplier"));
    }
}
