using Regions.Contracts;
using Xunit;

namespace Regions.Engine.Tests;

/// <summary>
/// Step 9d: two kinds of good the engine treats differently.
///   - Weightless (office services; CS2 1.7.0f1 V-41: no stock, no truck, no path): traded between linked cities and
///     with the world with no freight and no congestion, in any mode, putting nothing on a link or world connection;
///     tariffs still apply.
///   - Local (the shops' services): never traded; sold only where it is made.
/// Basic region (Fixture): Ironvale (city-a) spares 300 steel; Carford (city-b) needs 500, with a 100 km road to the world.
/// </summary>
public class WeightlessAndLocalGoodsTests
{
    private static Fixture Weightless(Action<Fixture>? edit = null)
    {
        var f = Fixture.GoldenBasic();
        f.SteelGood.Weightless = true;
        edit?.Invoke(f);
        return f;
    }

    [Fact]
    public void A_weightless_good_pays_no_freight_from_a_city_or_the_world()
    {
        var q = Weightless().Quote();
        var a = q.From("city-a");
        Assert.True(a.Eligible);
        Assert.Equal(100, a.LandedPrice!.Value, 9);           // the producer price: no freight over the 400 km
        Assert.Equal(0, a.Freight!.Value, 9);
        Assert.Empty(a.Path);                                 // nothing travels
        Assert.Equal(128, q.World().LandedPrice!.Value, 9);   // the world price: no freight on the 100 km road
        Assert.Same(a, q.Selected());
    }

    [Fact]
    public void A_weightless_good_puts_nothing_on_a_link_or_world_connection_even_when_they_are_full()
    {
        var f = Weightless(f =>
        {
            f.Manifest.Parameters.Congestion = new CongestionRule();
            foreach (var l in f.Manifest.Links) l.CapacityPerDay = 1;
            f.Manifest.WorldGateways[0].CapacityPerDay = 1;
            f.Steel("city-a").RealizedOutputPerGameDay = 0;   // nothing in the region: Carford buys from the world
        });
        var traffic = new LandedCostEngine().Traffic(f.State());
        Assert.All(traffic.Links.Values, l => Assert.Equal(0, l.Flow, 9));
        Assert.All(traffic.Gateways.Values, g => Assert.Equal(0, g.Flow, 9));
        var world = f.Quote().World();
        Assert.Equal(0, world.Congestion!.Value, 9);
        Assert.Equal(128, world.LandedPrice!.Value, 9);
        // The same good with weight jams both: the world connection takes 500 a day for a capacity of 1.
        f.SteelGood.Weightless = false;
        Assert.True(new LandedCostEngine().Traffic(f.State()).Gateways.Values.Single().Flow > 400);
    }

    [Fact]
    public void A_weightless_good_is_not_limited_by_mode()
    {
        // Steel that could only fly: no air link or air world connection exists, yet as a weightless good it still trades.
        var f = Weightless(f => f.SetSteelModes(TransportMode.Air));
        var q = f.Quote();
        Assert.True(q.From("city-a").Eligible);
        Assert.True(q.World().Eligible);
        Assert.Equal(100, new LandedCostEngine().WorldExportPrice(f.State(), "city-a", "Steel")!.Value, 9);   // it can export
        // As a good with weight, it cannot move at all.
        f.SteelGood.Weightless = false;
        Assert.False(f.Quote().From("city-a").Eligible);
        Assert.Null(new LandedCostEngine().WorldExportPrice(f.State(), "city-a", "Steel"));
    }

    [Fact]
    public void Tariffs_still_apply_to_a_weightless_good()
    {
        var f = Weightless(f =>
        {
            f.Manifest.Parameters.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 10 });
            f.Steel("city-a").RealizedOutputPerGameDay = 0;
        });
        var world = f.Quote().World();
        Assert.Equal(12.8, world.Tariff!.Value, 9);
        Assert.Equal(140.8, world.LandedPrice!.Value, 9);
        Assert.Equal(0, world.Freight!.Value, 9);
    }

    [Fact]
    public void A_weightless_good_still_needs_some_link_to_another_city()
    {
        // Lonepeak (city-c) has no link at all: its spare is offered to nobody.
        var q = Weightless().Quote();
        Assert.Equal(ExcludedReason.NoPath, q.From("city-c").ExcludedReason);
    }

    [Fact]
    public void What_a_city_buys_of_a_weightless_good_from_the_region_is_spread_over_the_sellers_by_their_spare()
    {
        // A fourth city, Westmoor, linked to Carford, spares 100. Without freight the two sellers cost the same (100, under
        // the world's 128), so Carford's 500 is split over them like their spare, 300 : 100.
        var f = Weightless(f =>
        {
            f.Manifest.Cities.Add(new CityEntry { CityId = "city-d", DisplayName = "Westmoor" });
            f.Manifest.Links.Add(new LinkEntry
            {
                LinkId = "db-road-01", Mode = TransportMode.Road, DistanceKm = 30,
                A = new EndpointRef { CityId = "city-d", EndpointKey = "oc-road-1" }, B = new EndpointRef { CityId = "city-b", EndpointKey = "oc-road-west-01" },
            });
            f.Snapshots.Add(new CitySnapshot
            {
                CityId = "city-d", Seq = 1,
                Resources = { new ResourceObservation { ResourceId = "Steel", RealizedOutputPerGameDay = 300, InputUsePerGameDay = 200, CapacityEstimatePerGameDay = 400, ProducerCompanyCount = 1 } },
                OutsideConnections = { new OutsideConnectionInfo { EndpointKey = "oc-road-1", Kind = ConnectionKind.Transport, TransportModes = { TransportMode.Road } } },
            });
        });
        var traffic = new LandedCostEngine().Traffic(f.State());
        Assert.Equal(500 * 300 / 400.0, traffic.SalesOf("city-a", "Steel"), 9);
        Assert.Equal(500 * 100 / 400.0, traffic.SalesOf("city-d", "Steel"), 9);
        // With weight, the cheapest route takes it all (Westmoor is 30 km away by road: 5 freight against Ironvale's 34).
        f.SteelGood.Weightless = false;
        traffic = new LandedCostEngine().Traffic(f.State());
        Assert.Equal(500, traffic.SalesOf("city-d", "Steel"), 9);
        Assert.Equal(0, traffic.SalesOf("city-a", "Steel"), 9);
    }

    [Fact]
    public void A_local_good_is_never_traded()
    {
        var f = Fixture.GoldenBasic();
        f.SteelGood.Local = true;
        f.Manifest.Parameters.Congestion = new CongestionRule();
        f.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1 };
        var q = f.Quote();
        Assert.Empty(q.Offers);
        Assert.Null(q.SelectedOfferIndex);
        var engine = new LandedCostEngine();
        var state = f.State();
        Assert.All(engine.Traffic(state).Links.Values, l => Assert.Equal(0, l.Flow, 9));
        Assert.Empty(engine.Markets(state, "Steel"));
        Assert.Null(engine.WorldExportPrice(state, "city-a", "Steel"));
        var signals = SignalPlanner.Step(null, state, engine);
        Assert.All(signals.Signals.Where(s => s.ResourceId == "Steel"), s => { Assert.Null(s.Buy.Target); Assert.Null(s.Sell.Target); });
    }
}
