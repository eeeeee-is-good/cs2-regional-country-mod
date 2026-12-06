using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Supply and demand behave the way the textbook says, on random regions with scarcity pricing on:
/// more supply never raises a price, more demand never lowers one, premiums stay within the cap.
/// </summary>
public class ScarcityPropertyTests
{
    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 150).Select(i => new object[] { i });

    /// <summary>Random region with scarcity pricing on, with a random slope and cap.</summary>
    private static RegionScenario Region(int seed)
    {
        var region = RandomRegions.Build(seed);
        var rng = new Random(seed + 10_000);
        region.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = new[] { 0.1, 0.25, 1.0, 5.0 }[rng.Next(4)], MaxPremium = new[] { 0.2, 1.0, 3.0 }[rng.Next(3)] };
        return region;
    }

    /// <summary>The price each city pays: its selected offer, or +infinity when nothing reaches it.</summary>
    private static Dictionary<string, double> Prices(RegionState state)
    {
        var engine = new LandedCostEngine();
        return state.Manifest.Cities.ToDictionary(c => c.CityId, c =>
        {
            var q = engine.Quote(state, new QuoteRequest { DestCityId = c.CityId, ResourceId = "Steel" });
            return q.SelectedOfferIndex is int i ? q.Offers[i].LandedPrice!.Value : double.PositiveInfinity;
        });
    }

    private static ResourceObservation? Steel(RegionScenario r, string city) =>
        r.LatestSnapshots.Single(p => p.CityId == city).Resources.FirstOrDefault();

    [Theory]
    [MemberData(nameof(Seeds))]
    public void More_supply_never_raises_any_price(int seed)
    {
        var region = Region(seed);
        var before = Prices(region.ToState());
        foreach (var city in region.Manifest.Cities.Select(c => c.CityId))
        {
            var steel = Steel(region, city);
            if (steel?.RealizedOutputPerGameDay is not double output) continue;
            steel.RealizedOutputPerGameDay = output + 400;
            var after = Prices(region.ToState());
            steel.RealizedOutputPerGameDay = output;
            foreach (var (c, p) in after)
                Assert.True(p <= before[c] + 1e-6, $"seed {seed}: +400 output in {city} raised {c} from {before[c]} to {p}");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void More_demand_never_lowers_any_price(int seed)
    {
        var region = Region(seed);
        var before = Prices(region.ToState());
        foreach (var city in region.Manifest.Cities.Select(c => c.CityId))
        {
            var steel = Steel(region, city);
            if (steel?.InputUsePerGameDay is not double use) continue;
            steel.InputUsePerGameDay = use + 400;
            var after = Prices(region.ToState());
            steel.InputUsePerGameDay = use;
            foreach (var (c, p) in after)
                Assert.True(p >= before[c] - 1e-6, $"seed {seed}: +400 use in {city} lowered {c} from {before[c]} to {p}");
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void Prices_stay_between_the_producer_price_and_the_import_price(int seed)
    {
        var region = Region(seed);
        var state = region.ToState();
        var rule = region.Manifest.Parameters.Scarcity!;
        foreach (var m in new LandedCostEngine().Markets(state, "Steel"))
        {
            Assert.InRange(m.Premium, 0, rule.MaxPremium * m.BasePrice + 1e-9);
            Assert.True(m.Pressure >= 0 && double.IsFinite(m.Pressure));
            // Nobody buys here: the price is the base price, or it rests at a buyer's switch price where that buyer is
            // exactly indifferent and the tie goes to its other option.
            if (m.Buyers.All(b => b.Status == BuyerStatus.PricedOut))
                Assert.True(m.Premium <= 1e-9 || m.Buyers.Any(b => Math.Abs(b.SwitchPrice - m.GatePrice) <= 1e-9),
                            $"seed {seed}: {m.CityId} has premium {m.Premium} with no buyer and no tie");
        }

        // Stability rules (docs/PLAN.md): every price is made of finite, non-negative parts that add up; a region
        // city's price is at least the producer price and its premium within the cap; and what a city pays is never
        // more than importing from the world, when it can import.
        var engine = new LandedCostEngine();
        var basePrice = state.Manifest.Parameters.ResourcePrices.Single().RegionalProducerPriceIndex;
        foreach (var city in state.Manifest.Cities)
        {
            var q = engine.Quote(state, new QuoteRequest { DestCityId = city.CityId, ResourceId = "Steel" });
            foreach (var o in q.Offers.Where(o => o.Eligible))
            {
                foreach (var v in new[] { o.ProducerPrice, o.ScarcityPremium, o.Freight, o.Tariff, o.LandedPrice })
                    Assert.True(v is double d && double.IsFinite(d) && d >= 0, $"seed {seed}: bad price part {v}");
                Assert.Equal(o.LandedPrice!.Value, o.ProducerPrice!.Value + o.ScarcityPremium!.Value + o.Freight!.Value + o.Tariff!.Value, 9);
                if (o.OriginKind == OriginKind.City)
                {
                    Assert.True(o.LandedPrice >= basePrice - 1e-9, $"seed {seed}: {city.CityId} pays {o.LandedPrice} below the producer price");
                    Assert.InRange(o.ScarcityPremium!.Value, 0, rule.MaxPremium * basePrice + 1e-9);
                    Assert.Equal(0, o.Tariff);
                }
                else Assert.Equal(0, o.ScarcityPremium);
            }
            var world = q.Offers.Where(o => o.Eligible && o.OriginKind == OriginKind.World).Select(o => o.LandedPrice!.Value).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (q.SelectedOfferIndex is int i) Assert.True(q.Offers[i].LandedPrice <= world + 1e-9, $"seed {seed}: {city.CityId} pays more than importing");
            else Assert.True(double.IsPositiveInfinity(world), $"seed {seed}: {city.CityId} can import but nothing was selected");
        }
    }

    [Fact]
    public void Solving_is_deterministic()
    {
        for (var seed = 0; seed < 20; seed++)
            Assert.Equal(Prices(Region(seed).ToState()), Prices(Region(seed).ToState()));
    }
}
