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
