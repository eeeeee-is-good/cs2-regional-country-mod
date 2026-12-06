using Regions.Contracts;
using Xunit;

namespace Regions.Engine.Tests;

/// <summary>Golden scenarios G01-G03 (log §18.6), route/mode rules (§16, §18.4 #1-3), supply and precedence.</summary>
public class ScenarioTests
{
    // ---- G01: no link means no benefit ----

    [Fact]
    public void G01_no_link_means_NoPath_and_world_fallback()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        var q = f.Quote();
        Q.AssertExcluded(q.From("city-a"), ExcludedReason.NoPath);
        Assert.Same(q.World(), q.Selected());
        Assert.Equal(140, q.Selected()!.LandedPrice);
    }

    [Fact]
    public void G01_without_world_gateway_nothing_is_selected()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        f.Manifest.WorldGateways.Clear();
        var q = f.Quote();
        Assert.All(q.Offers, o => Assert.False(o.Eligible));
        Assert.DoesNotContain(q.Offers, o => o.OriginKind == OriginKind.World);
        Assert.Null(q.SelectedOfferIndex);
    }

    [Fact]
    public void Invariant1_raising_unreachable_supply_does_not_change_quote()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        var before = Q.Decision(f.Quote());
        f.Steel("city-a").RealizedOutputPerGameDay = 1e6;
        f.Steel("city-a").CapacityEstimatePerGameDay = 1e6;
        Assert.Equal(before, Q.Decision(f.Quote()));
    }

    // ---- G02: a road link means an eligible offer ----

    [Fact]
    public void G02_road_link_gives_eligible_offer_but_world_wins_at_400km()
    {
        var f = Fixture.GoldenBasic();
        f.RemoveLink("ab-rail-01");
        var q = f.Quote();
        Q.AssertEligible(q.From("city-a"), 142, "ab-road-01");
        Assert.Same(q.World(), q.Selected()); // log §16.5: 142 > 140
    }

    [Fact]
    public void G02_nearby_road_supplier_wins()
    {
        var f = Fixture.GoldenBasic();
        f.RemoveLink("ab-rail-01");
        f.Link("ab-road-01").DistanceKm = 50;
        var q = f.Quote();
        Q.AssertEligible(q.From("city-a"), 107, "ab-road-01"); // log §16.5: 100 + 2 + 0.10 x 50
        Assert.Same(q.From("city-a"), q.Selected());
    }

    // ---- G03: road vs rail ----

    [Fact]
    public void G03_rail_wins_long_haul_road_wins_short_haul()
    {
        var f = Fixture.GoldenBasic();
        Q.AssertEligible(f.Quote().From("city-a"), 134, "ab-rail-01");

        f.Link("ab-rail-01").DistanceKm = 50;
        f.Link("ab-road-01").DistanceKm = 50;
        Q.AssertEligible(f.Quote().From("city-a"), 107, "ab-road-01"); // road 7 < rail 20
    }

    [Fact]
    public void G03_landed_price_follows_declared_formula_and_never_falls_with_distance()
    {
        var previous = double.NegativeInfinity;
        foreach (var d in new[] { 0, 1, 10, 50, 100, 266, 267, 400, 1000, 5000 })
        {
            var f = Fixture.GoldenBasic();
            f.Link("ab-rail-01").DistanceKm = d;
            f.Link("ab-road-01").DistanceKm = d;
            var landed = f.Quote().From("city-a").LandedPrice!.Value;
            Assert.Equal(100 + Math.Min(2 + 0.1 * d, 18 + 0.04 * d), landed, 9);
            Assert.True(landed >= previous, $"landed price fell from {previous} to {landed} at {d} km");
            previous = landed;
        }
    }

    [Fact]
    public void Network_test_severing_rail_removes_benefit_and_reconnecting_restores_it()
    {
        var f = Fixture.GoldenBasic();
        var baseline = Q.Decision(f.Quote());
        var rail = f.Link("ab-rail-01");
        f.RemoveLink("ab-rail-01");
        Assert.Equal(142, f.Quote().From("city-a").LandedPrice);
        f.Manifest.Links.Add(rail);
        Assert.Equal(baseline, Q.Decision(f.Quote()));
    }

    // ---- Path correctness (§18.4 #2) ----

    [Fact]
    public void Broken_links_are_not_usable()
    {
        var f = Fixture.GoldenBasic();
        f.Link("ab-rail-01").Broken = true;
        Q.AssertEligible(f.Quote().From("city-a"), 142, "ab-road-01");
    }

    [Fact]
    public void Utility_connection_cannot_carry_freight()
    {
        var f = Fixture.GoldenBasic();
        f.RemoveLink("ab-road-01");
        f.Link("ab-rail-01").A.EndpointKey = "oc-power-north-01";
        Q.AssertExcluded(f.Quote().From("city-a"), ExcludedReason.NoPath);
    }

    [Fact]
    public void Endpoint_that_does_not_list_the_mode_is_not_usable()
    {
        var f = Fixture.GoldenBasic();
        f.RemoveLink("ab-road-01");
        f.Link("ab-rail-01").B.EndpointKey = "oc-road-west-01"; // a road gate used for a rail link
        Q.AssertExcluded(f.Quote().From("city-a"), ExcludedReason.NoPath);
    }

    [Fact]
    public void One_way_link_only_carries_goods_in_its_direction()
    {
        var f = Fixture.GoldenBasic();
        f.RemoveLink("ab-road-01");
        var rail = f.Link("ab-rail-01");
        rail.Bidirectional = false; // a = city-a, b = city-b: A -> B only
        Q.AssertEligible(f.Quote().From("city-a"), 134, "ab-rail-01");

        (rail.A, rail.B) = (rail.B, rail.A); // now B -> A only
        Q.AssertExcluded(f.Quote().From("city-a"), ExcludedReason.NoPath);
    }

    [Fact]
    public void Resource_mode_restriction_gives_ModeIncompatible()
    {
        var f = Fixture.GoldenBasic();
        f.SetSteelModes(TransportMode.Ship);
        var q = f.Quote();
        Q.AssertExcluded(q.From("city-a"), ExcludedReason.ModeIncompatible);
        Q.AssertExcluded(q.From("city-c"), ExcludedReason.NoPath); // no path in any mode stays NoPath
        Q.AssertExcluded(q.World(), ExcludedReason.ModeIncompatible);
        Assert.Null(q.SelectedOfferIndex);
    }

    [Fact]
    public void Resource_mode_restriction_picks_the_allowed_mode_even_if_dearer()
    {
        var f = Fixture.GoldenBasic();
        f.SetSteelModes(TransportMode.Road);
        Q.AssertEligible(f.Quote().From("city-a"), 142, "ab-road-01");
    }

    [Fact]
    public void Transit_through_an_intermediate_city_is_allowed()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        AddCityD(f);
        f.Manifest.Links.Add(RoadLink("ad-road-01", "city-a", "oc-road-east-01", "city-d", "oc-road-1", 10));
        f.Manifest.Links.Add(RoadLink("db-road-01", "city-d", "oc-road-2", "city-b", "oc-road-west-01", 10));
        var q = f.Quote();
        Q.AssertEligible(q.From("city-a"), 106, "ad-road-01", "db-road-01");
    }

    [Fact]
    public void Transit_needs_the_intermediate_city_snapshot()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        AddCityD(f);
        f.Manifest.Links.Add(RoadLink("ad-road-01", "city-a", "oc-road-east-01", "city-d", "oc-road-1", 10));
        f.Manifest.Links.Add(RoadLink("db-road-01", "city-d", "oc-road-2", "city-b", "oc-road-west-01", 10));
        f.Snapshots.RemoveAll(s => s.CityId == "city-d");
        Q.AssertExcluded(f.Quote().From("city-a"), ExcludedReason.NoPath);
    }

    [Fact]
    public void Missing_mode_cost_makes_that_mode_unusable()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Parameters.ModeCosts.RemoveAll(c => c.Mode == TransportMode.Rail);
        Q.AssertEligible(f.Quote().From("city-a"), 142, "ab-road-01");

        f.Manifest.Parameters.ModeCosts.RemoveAll(c => c.Mode == TransportMode.Road);
        var q = f.Quote();
        Q.AssertExcluded(q.From("city-a"), ExcludedReason.NoPath);
        Q.AssertExcluded(q.World(), ExcludedReason.NoWorldGateway);
        Assert.Null(q.SelectedOfferIndex);
    }

    [Fact]
    public void World_gateway_must_resolve_to_a_destination_transport_endpoint()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.WorldGateways[0].EndpointKey = "oc-water-west-01"; // a utility connection
        Q.AssertExcluded(f.Quote().World(), ExcludedReason.NoWorldGateway);
    }

    // ---- Supply (SupplyRule.cs): a figure is used when known, ignored when not ----

    [Theory]
    [InlineData(null, 700.0, 1200.0, ExcludedReason.UnknownSupply, null)]
    [InlineData(1000.0, null, 1200.0, ExcludedReason.UnknownSupply, null)]
    [InlineData(null, null, null, ExcludedReason.UnknownSupply, null)]
    [InlineData(700.0, 700.0, 1200.0, ExcludedReason.NoSupply, 0.0)]
    [InlineData(500.0, 700.0, 1200.0, ExcludedReason.NoSupply, -200.0)]
    [InlineData(1000.0, 700.0, 0.0, ExcludedReason.NoSupply, 0.0)]
    [InlineData(0.0, 500.0, null, ExcludedReason.NoSupply, -500.0)]
    public void Supply_exclusions(double? output, double? inputUse, double? capacity, ExcludedReason reason, double? effective)
    {
        var f = Fixture.GoldenBasic();
        var steel = f.Steel("city-a");
        (steel.RealizedOutputPerGameDay, steel.InputUsePerGameDay, steel.CapacityEstimatePerGameDay) = (output, inputUse, capacity);
        var a = f.Quote().From("city-a");
        Q.AssertExcluded(a, reason);
        Assert.Equal(effective, a.EffectiveRegionalOfferPerGameDay);
    }

    [Theory]
    [InlineData(1000.0, 700.0, 1200.0, 300.0)] // spare = output - use
    [InlineData(1000.0, 700.0, null, 300.0)]   // unknown capacity: not capped
    [InlineData(1000.0, 700.0, 250.0, 250.0)]  // capacity caps the spare
    public void Known_figures_give_the_spare(double? output, double? inputUse, double? capacity, double effective)
    {
        var f = Fixture.GoldenBasic();
        var steel = f.Steel("city-a");
        (steel.RealizedOutputPerGameDay, steel.InputUsePerGameDay, steel.CapacityEstimatePerGameDay) = (output, inputUse, capacity);
        var a = f.Quote().From("city-a");
        Q.AssertEligible(a, 134, "ab-rail-01"); // without scarcity pricing, supply never changes the price
        Assert.Equal(effective, a.EffectiveRegionalOfferPerGameDay!.Value, 9);
    }

    [Theory]
    [InlineData(0.0, 500.0, 500.0)]
    [InlineData(800.0, 500.0, 0.0)]
    [InlineData(null, 500.0, null)]
    [InlineData(100.0, null, null)]
    public void Demand_is_the_known_deficit(double? output, double? use, double? deficit) =>
        Assert.Equal(deficit, DemandRule.Deficit(new ResourceObservation { ResourceId = "Steel", RealizedOutputPerGameDay = output, InputUsePerGameDay = use }));

    [Fact]
    public void Capacity_caps_the_effective_offer()
    {
        var f = Fixture.GoldenBasic();
        f.Steel("city-a").CapacityEstimatePerGameDay = 100;
        var a = f.Quote().From("city-a");
        Assert.True(a.Eligible);
        Assert.Equal(100, a.EffectiveRegionalOfferPerGameDay);
    }

    // ---- Exclusion precedence: UnknownResource -> NoPath/ModeIncompatible -> UnknownSupply -> NoSupply ----

    [Fact]
    public void Precedence_NoPath_beats_UnknownSupply()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Links.Clear();
        f.Steel("city-a").RealizedOutputPerGameDay = null;
        Q.AssertExcluded(f.Quote().From("city-a"), ExcludedReason.NoPath);
    }

    [Fact]
    public void Unknown_resource_excludes_every_offer()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Parameters.ResourcePrices.Clear();
        var q = f.Quote();
        Assert.All(q.Offers, o => Q.AssertExcluded(o, ExcludedReason.UnknownResource));
        Assert.Null(q.SelectedOfferIndex);

        f = Fixture.GoldenBasic();
        f.Resources.Clear();
        Assert.All(f.Quote().Offers, o => Q.AssertExcluded(o, ExcludedReason.UnknownResource));
    }

    [Fact]
    public void Cities_without_the_resource_or_a_snapshot_make_no_offer()
    {
        var f = Fixture.GoldenBasic();
        f.Snapshots.RemoveAll(s => s.CityId == "city-c");
        f.City("city-a").Resources.Clear();
        var q = f.Quote();
        Assert.Equal(new[] { OriginKind.World }, q.Offers.Select(o => o.OriginKind));
    }

    // ---- helpers ----

    internal static void AddCityD(Fixture f)
    {
        f.Manifest.Cities.Add(new CityEntry { CityId = "city-d", DisplayName = "Midway (transit)" });
        var d = new CitySnapshot
        {
            CityId = "city-d",
            Seq = 1,
            OutsideConnections =
            {
                new OutsideConnectionInfo { EndpointKey = "oc-road-1", Kind = ConnectionKind.Transport, TransportModes = { TransportMode.Road } },
                new OutsideConnectionInfo { EndpointKey = "oc-road-2", Kind = ConnectionKind.Transport, TransportModes = { TransportMode.Road } },
            },
        };
        f.Snapshots.Add(d);
    }

    internal static LinkEntry RoadLink(string id, string cityA, string keyA, string cityB, string keyB, double km) => new()
    {
        LinkId = id,
        A = new EndpointRef { CityId = cityA, EndpointKey = keyA },
        B = new EndpointRef { CityId = cityB, EndpointKey = keyB },
        Mode = TransportMode.Road,
        DistanceKm = km,
        Bidirectional = true,
    };
}
