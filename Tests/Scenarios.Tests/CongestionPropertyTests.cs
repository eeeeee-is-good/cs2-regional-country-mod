using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>Step 5 on random regions with congestion and scarcity on: bounded prices, settled flows, determinism.</summary>
public class CongestionPropertyTests
{
    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 120).Select(i => new object[] { i });

    private static RegionScenario Region(int seed, bool scarcity = true)
    {
        var region = RandomRegions.Build(seed);
        var rng = new Random(seed + 20_000);
        region.Manifest.Parameters.Scarcity = scarcity ? new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 } : null;
        region.Manifest.Parameters.Congestion = new CongestionRule { MaxMultiplier = new[] { 2.0, 4.0, 8.0 }[rng.Next(3)] };
        foreach (var c in region.Manifest.Parameters.ModeCosts) c.CapacityPerDay = new[] { 100.0, 400.0, 1500.0 }[rng.Next(3)];
        foreach (var l in region.Manifest.Links.Where(_ => rng.Next(3) == 0)) l.CapacityPerDay = rng.Next(50, 1000);
        return region;
    }

    private static Dictionary<string, double> Prices(RegionState state)
    {
        var engine = new LandedCostEngine();
        return state.Manifest.Cities.ToDictionary(c => c.CityId, c =>
        {
            var q = engine.Quote(state, new QuoteRequest { DestCityId = c.CityId, ResourceId = "Steel" });
            return q.SelectedOfferIndex is int i ? q.Offers[i].LandedPrice!.Value : double.PositiveInfinity;
        });
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Congested_prices_are_bounded_and_add_up(int seed)
    {
        var region = Region(seed);
        var state = region.ToState();
        var engine = new LandedCostEngine();
        var max = region.Manifest.Parameters.Congestion!.MaxMultiplier;
        foreach (var l in engine.Traffic(state).Links.Values) Assert.InRange(l.Multiplier, 1, max + 1e-9);
        foreach (var city in state.Manifest.Cities)
        {
            var q = engine.Quote(state, new QuoteRequest { DestCityId = city.CityId, ResourceId = "Steel" });
            foreach (var o in q.Offers.Where(o => o.Eligible))
            {
                foreach (var v in new[] { o.ProducerPrice, o.ScarcityPremium, o.Freight, o.Congestion, o.Tariff, o.LandedPrice })
                    Assert.True(v is double d && double.IsFinite(d) && d >= 0, $"seed {seed}: bad price part {v}");
                Assert.Equal(o.LandedPrice!.Value, o.ProducerPrice!.Value + o.ScarcityPremium!.Value + o.Freight!.Value + o.Congestion!.Value + o.Tariff!.Value, 9);
                Assert.True(o.Congestion <= (max - 1) * o.Freight + 1e-6, $"seed {seed}: congestion {o.Congestion} on freight {o.Freight}");
            }
            var shares = engine.Traffic(state).SourcesOf(city.CityId, "Steel");
            if (shares.Count > 0) Assert.Equal(1, shares.Sum(s => s.Share), 9);
        }
    }

    /// <summary>With congestion alone, more capacity on a link never makes any city pay more.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void More_capacity_never_raises_any_price(int seed) => AssertCapacityHelps(seed, scarcity: false, tolerance: 1e-6);

    /// <summary>
    /// With scarcity pricing too, more capacity can raise a price a little: a wider road lets more cities lean on the same
    /// producer, its price climbs, and a city already buying there pays more. That is supply and demand, not a fault;
    /// across these random regions it stays under 1%.
    /// </summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void With_scarcity_more_capacity_raises_a_price_by_at_most_one_percent(int seed) => AssertCapacityHelps(seed, scarcity: true, tolerance: 0.01);

    private static void AssertCapacityHelps(int seed, bool scarcity, double tolerance)
    {
        var region = Region(seed, scarcity);
        var before = Prices(region.ToState());
        foreach (var link in region.Manifest.Links)
        {
            var original = link.CapacityPerDay;
            link.CapacityPerDay = (original ?? region.Manifest.Parameters.ModeCosts.FirstOrDefault(c => c.Mode == link.Mode)?.CapacityPerDay ?? 0) * 2 + 100;
            var after = Prices(region.ToState());
            link.CapacityPerDay = original;
            foreach (var (city, p) in after)
                Assert.True(p <= before[city] + tolerance * Math.Max(1, before[city]) || double.IsInfinity(before[city]),
                            $"seed {seed}: more capacity on {link.LinkId} raised {city} from {before[city]} to {p}");
        }
    }

    [Fact]
    public void Congested_solving_is_deterministic()
    {
        for (var seed = 0; seed < 20; seed++)
            Assert.Equal(Prices(Region(seed).ToState()), Prices(Region(seed).ToState()));
    }
}
