using Regions.Contracts;
using Regions.Simulator;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: seeded big regions with every good of the "chains" defaults (grain, food, ore, steel, oil, plastics, cars,
/// shops' services, office services), scarcity, congestion, visiting and a tariff switched on, for the speed test and the
/// "everything on together" runs. Every city has people (3,000 to 30,000) and shops; each industry is hosted by about a
/// third of the cities, sized to them; every city reports what its factories and households use. Cities are joined in a
/// chain plus extra links (road or rail, 20 to 150 km), and two or three of them have a port.
/// </summary>
public static class BigRegions
{
    public static RegionScenario Build(int cities, int seed)
    {
        var rng = new Random(seed + 123_000);
        var region = new RegionScenario($"big-{cities}-{seed}", $"{cities} cities, every good");
        var p = RegionDefaults.Chains();
        p.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        p.Congestion = new CongestionRule();
        p.Visits = new VisitRule();
        p.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 15 });
        p.ImportTariffs.Add(new ImportTariff { ResourceId = "Cars", AdValoremPercent = 10 });
        region.Manifest.Parameters = p;

        var people = Enumerable.Range(0, cities).Select(_ => (double)rng.Next(3, 31) * 1000).ToArray();
        var producers = p.Industries.Where(i => i.Zone != ZoneType.Commercial).ToList();
        var hosts = producers.ToDictionary(i => i.Id, _ => new SortedSet<int>());
        foreach (var i in producers)
            for (var k = 0; k < Math.Max(1, cities / 3); k++) hosts[i.Id].Add(rng.Next(cities));

        for (var c = 0; c < cities; c++)
        {
            var id = $"c{c:D2}";
            region.City(id, $"City {c}");
            var city = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail).People(people[c], p.PeopleGroups);
            var output = new Dictionary<string, double>();
            var capacity = new Dictionary<string, (double Capacity, int Companies)>();
            foreach (var ind in producers.Where(i => hosts[i.Id].Contains(c)))
            {
                var units = people[c] * (0.03 + 0.1 * rng.NextDouble()) / ind.JobsPerUnit.Values.Sum();
                var companies = Math.Max(1, (int)Math.Round(units / ind.CapacityPerCompany));
                var cap = companies * ind.CapacityPerCompany;
                capacity[ind.Good] = (cap, companies);
                output[ind.Good] = Math.Round(cap * (0.6 + 0.3 * rng.NextDouble()));
            }
            var use = p.Goods.Where(g => !g.Local).ToDictionary(g => g.Id, g => people[c] * g.HouseholdUsePerPerson + (rng.Next(3) == 0 ? rng.Next(0, 200) : 0));
            foreach (var ind in producers.Where(i => output.ContainsKey(i.Good)))
                foreach (var kv in ind.InputsPerUnit) use[kv.Key] += output[ind.Good] * kv.Value;
            foreach (var g in p.Goods.Where(g => !g.Local))
            {
                if (output.TryGetValue(g.Id, out var made)) city.Resource(g.Id, made, Math.Round(use[g.Id]), capacity[g.Id].Capacity, capacity[g.Id].Companies);
                else if (use[g.Id] > 0) city.Resource(g.Id, 0, Math.Round(use[g.Id]), null, 0);
            }
            region.Publish(city.Capture());
        }

        var links = cities - 1 + rng.Next(cities / 2, cities + 1);
        for (var k = 0; k < links; k++)
        {
            var a = k < cities - 1 ? k : rng.Next(cities);
            var b = k < cities - 1 ? k + 1 : (a + rng.Next(1, cities)) % cities;
            var mode = rng.Next(2) == 0 ? TransportMode.Road : TransportMode.Rail;
            var gate = "oc-" + mode.ToString().ToLowerInvariant();
            region.Link($"l{k:D2}", $"c{a:D2}", gate, $"c{b:D2}", gate, mode, rng.Next(20, 151));
        }
        region.WorldGateway("c00", "oc-road", TransportMode.Road, rng.Next(50, 300));
        region.WorldGateway($"c{cities - 1:D2}", "oc-road", TransportMode.Road, rng.Next(50, 300));
        if (cities > 4) region.WorldGateway($"c{cities / 2:D2}", "oc-rail", TransportMode.Rail, rng.Next(50, 300));
        return region;
    }
}
