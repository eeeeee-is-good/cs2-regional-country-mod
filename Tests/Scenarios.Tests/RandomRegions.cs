using Regions.Contracts;
using Regions.Simulator;

namespace Regions.ScenarioTests;

/// <summary>Seeded random regions for property and stability tests. A failure prints the seed, so the region can be
/// rebuilt exactly.</summary>
public static class RandomRegions
{
    /// <summary>Seeded random region built from SyntheticCity: 2-6 cities, random road/rail/ship/air links, optional world gateway.</summary>
    public static RegionScenario Build(int seed)
    {
        var rng = new Random(seed);
        var n = rng.Next(2, 7);
        var region = new RegionScenario($"random-{seed}", "random");
        var modes = new[] { TransportMode.Road, TransportMode.Rail, TransportMode.Ship, TransportMode.Air };

        for (var i = 0; i < n; i++)
        {
            var id = $"c{i}";
            region.City(id, $"City {i}");
            var city = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail).Gate("oc-ship", TransportMode.Ship);
            if (rng.Next(3) != 0)
                city.Resource("Steel", rng.Next(0, 2000), rng.Next(0, 1000), rng.Next(4) == 0 ? null : rng.Next(0, 2000));
            region.Publish(city.Capture());
        }

        var linkCount = rng.Next(0, 2 * n + 1);
        for (var k = 0; k < linkCount; k++)
        {
            var a = rng.Next(n);
            var b = (a + rng.Next(1, n)) % n;
            var mode = modes[rng.Next(modes.Length)];
            var gate = mode == TransportMode.Air ? "oc-road" : "oc-" + mode.ToString().ToLowerInvariant();
            region.Link($"l{k:D2}", $"c{a}", gate, $"c{b}", gate, mode,
                        rng.Next(4) == 0 ? 0 : Math.Round(rng.NextDouble() * 800, 2),
                        bidirectional: rng.Next(3) != 0, broken: rng.Next(4) == 0);
        }
        for (var i = 0; i < n; i++)
            if (rng.Next(3) == 0) region.WorldGateway($"c{i}", "oc-road", TransportMode.Road, rng.Next(0, 300));

        if (rng.Next(2) == 0) region.ImportTariff("Steel", rng.Next(0, 60), rng.Next(3) == 0 ? rng.Next(0, 20) : 0);
        return region;
    }
}

/// <summary>Seeded random regions with supply chains (grain, food, ore, steel) and random settings, for long runs.</summary>
public static class RandomChainRegions
{
    private static readonly string[] Goods = { "Grain", "Food", "Ore", "Steel" };

    public static RegionScenario Build(int seed)
    {
        var rng = new Random(seed);
        var region = new RegionScenario($"chains-{seed}", "random chains");
        var p = RegionDefaults.Chains();
        p.Scarcity = rng.Next(4) == 0 ? null : new ScarcityRule { PremiumSlope = new[] { 0.1, 0.25, 1.0 }[rng.Next(3)], MaxPremium = new[] { 0.5, 1.0, 2.0 }[rng.Next(3)] };
        p.Congestion = rng.Next(4) == 0 ? null : new CongestionRule { MaxMultiplier = new[] { 2.0, 4.0, 8.0 }[rng.Next(3)] };
        foreach (var c in p.ModeCosts) c.CapacityPerDay = new[] { 300.0, 1000.0, 4000.0 }[rng.Next(3)];
        p.Prices.MaxStepFraction = new[] { 0.01, 0.02, 0.05 }[rng.Next(3)];
        p.CatchUp.MaxCompanyShare = new[] { 0.1, 0.15, 0.3 }[rng.Next(3)];
        p.CatchUp.MaxHouseholdShare = new[] { 0.05, 0.1, 0.2 }[rng.Next(3)];
        region.Manifest.Parameters = p;

        var n = rng.Next(3, 7);
        for (var i = 0; i < n; i++)
        {
            var id = $"c{i}";
            region.City(id, $"City {i}");
            var city = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail);
            foreach (var good in Goods)
            {
                if (rng.Next(3) == 0) continue;                              // this city has nothing to do with this good
                var industry = p.Industries.Single(x => x.Good == good);
                var companies = rng.Next(3) == 0 ? rng.Next(1, 8) : 0;
                var capacity = companies * industry.CapacityPerCompany;
                var output = capacity * (0.6 + 0.35 * rng.NextDouble());
                var use = rng.Next(0, 1500);
                city.Resource(good, Math.Round(output), use, capacity > 0 ? capacity : null, companies);
            }
            region.Publish(city.Capture());
        }

        var links = rng.Next(n - 1, 2 * n + 1);
        for (var k = 0; k < links; k++)
        {
            var a = k < n - 1 ? k : rng.Next(n);                                // the first n-1 links join every city
            var b = k < n - 1 ? k + 1 : (a + rng.Next(1, n)) % n;
            var mode = rng.Next(2) == 0 ? TransportMode.Road : TransportMode.Rail;
            region.Link($"l{k:D2}", $"c{a}", "oc-" + mode.ToString().ToLowerInvariant(), $"c{b}", "oc-" + mode.ToString().ToLowerInvariant(),
                        mode, rng.Next(20, 300));
        }
        region.WorldGateway("c0", "oc-road", TransportMode.Road, rng.Next(20, 200));   // at least one port
        if (rng.Next(2) == 0) region.WorldGateway($"c{n - 1}", "oc-road", TransportMode.Road, rng.Next(20, 200));

        // Every other region also has a one-industry town whose industry needs far more workers than it has people
        // (step 9b): it must neither empty out nor grow without bound. Its own generator, so the cities above are the
        // same as before.
        var extra = new Random(seed + 7_000);
        if (extra.Next(2) == 0)
        {
            var id = $"c{n}";
            region.City(id, $"City {n} (one industry)");
            var town = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail);
            var kind = extra.Next(2) == 0 ? "farm" : "ore-mine";
            var industry = p.Industries.Single(x => x.Id == kind);
            var companies = extra.Next(20, 40);
            var capacity = companies * industry.CapacityPerCompany;
            town.Resource(industry.Good, Math.Round(capacity * 0.9), extra.Next(0, 300), capacity, companies);
            region.Publish(town.Capture());
            var mode = extra.Next(2) == 0 ? TransportMode.Road : TransportMode.Rail;
            var gate = "oc-" + mode.ToString().ToLowerInvariant();
            region.Link("lx", id, gate, $"c{extra.Next(n)}", gate, mode, extra.Next(20, 300));
        }
        return region;
    }
}
