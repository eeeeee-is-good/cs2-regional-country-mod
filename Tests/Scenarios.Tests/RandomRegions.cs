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

    /// <summary>The chain settings as they were in steps 8 to 9b: grain, food, ore and steel, with no stages (a city's
    /// reported use split between businesses and households). Frozen here so these seeds keep the regions they had when
    /// the defaults grew (step 9c); RandomStagedChainRegions covers the new ones.</summary>
    public static ModelParameters Step8Chains()
    {
        var p = RegionDefaults.Chains();
        p.Goods.RemoveAll(g => !Goods.Contains(g.Id));
        p.Industries.RemoveAll(i => !Goods.Contains(i.Good));
        // Step 9d: no shops or offices here either (their goods are gone), nor the office services factories now use.
        foreach (var i in p.Industries) foreach (var k in i.InputsPerUnit.Keys.Where(k => !Goods.Contains(k)).ToList()) i.InputsPerUnit.Remove(k);
        foreach (var g in p.Goods) { g.Stage = null; g.HouseholdUsePerPerson = 0; }
        return p;
    }

    public static RegionScenario Build(int seed)
    {
        var rng = new Random(seed);
        var region = new RegionScenario($"chains-{seed}", "random chains");
        var p = Step8Chains();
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

/// <summary>
/// Step 9c: seeded random regions with three-step chains (raw -> part -> finished, cars needing both steel and plastics)
/// and people, built with their own generator so the older seeds above keep their regions. Every region has the whole
/// car chain somewhere (an ore mine, a steel mill, an oil well, a plastics plant, a car factory), plus farms and food
/// plants and extra industries at random; cities report people (4,000 to 30,000), and households use food and cars per
/// person. Some goods get an export price below the producer price, so exports can sell at a loss.
/// Step 9d: every city then gets shops (sized to its residents' spending) and city services, and one or two cities get
/// offices making the office services every factory and household uses a little; built with their own generator after
/// the rest, so the cities, industries and links above are the same as before.
/// Step 9e: visiting with random rates (day trips, overnight stays, trip distance, tourists, room per visitor on a link),
/// from its own generator, so the regions above are the same as before.
/// </summary>
public static class RandomStagedChainRegions
{
    /// <summary>The chain settings as they were in step 9c: no shops, offices or office services. The regions are built
    /// from these, so the seeds keep the regions they had; shops and offices are added afterwards.</summary>
    public static ModelParameters Step9cChains()
    {
        var p = RegionDefaults.Chains();
        var added = new[] { RegionDefaults.Services, RegionDefaults.OfficeServices };
        p.Goods.RemoveAll(g => added.Contains(g.Id));
        p.Industries.RemoveAll(i => added.Contains(i.Good));
        foreach (var i in p.Industries) foreach (var k in added) i.InputsPerUnit.Remove(k);
        return p;
    }

    public static RegionScenario Build(int seed)
    {
        var rng = new Random(seed + 90_000);
        var region = new RegionScenario($"staged-{seed}", "random staged chains");
        var p = Step9cChains();
        p.Scarcity = rng.Next(4) == 0 ? null : new ScarcityRule { PremiumSlope = new[] { 0.1, 0.25, 1.0 }[rng.Next(3)], MaxPremium = new[] { 0.5, 1.0, 2.0 }[rng.Next(3)] };
        p.Congestion = rng.Next(4) == 0 ? null : new CongestionRule { MaxMultiplier = new[] { 2.0, 4.0, 8.0 }[rng.Next(3)] };
        foreach (var c in p.ModeCosts) c.CapacityPerDay = new[] { 1000.0, 3000.0, 6000.0 }[rng.Next(3)];
        p.Prices.MaxStepFraction = new[] { 0.01, 0.02, 0.05 }[rng.Next(3)];
        foreach (var g in p.Goods) if (rng.Next(3) == 0) g.ExportPrice = Math.Round(g.ProducerPrice * (0.5 + 0.5 * rng.NextDouble()), 2);
        region.Manifest.Parameters = p;

        var n = rng.Next(3, 7);
        var people = Enumerable.Range(0, n).Select(_ => (double)rng.Next(4, 31) * 1000).ToArray();
        // Which city hosts each industry: the car chain always exists; every industry may appear in more cities.
        var hosts = p.Industries.ToDictionary(i => i.Id, _ => new HashSet<int>());
        foreach (var i in p.Industries) hosts[i.Id].Add(rng.Next(n));
        foreach (var i in p.Industries) if (rng.Next(3) == 0) hosts[i.Id].Add(rng.Next(n));

        for (var c = 0; c < n; c++)
        {
            var id = $"c{c}";
            region.City(id, $"City {c}");
            var city = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail).People(people[c], p.PeopleGroups);
            var output = new Dictionary<string, double>();
            var capacity = new Dictionary<string, (double Capacity, int Companies)>();
            foreach (var ind in p.Industries.Where(i => hosts[i.Id].Contains(c)))
            {
                // Sized to the city: its jobs at full capacity are 5% to 25% of its people.
                var jobsPerUnit = ind.JobsPerUnit.Values.Sum();
                var units = people[c] * (0.05 + 0.2 * rng.NextDouble()) / jobsPerUnit;
                var companies = Math.Max(1, (int)Math.Round(units / ind.CapacityPerCompany));
                var cap = companies * ind.CapacityPerCompany;
                capacity[ind.Good] = (cap, companies);
                output[ind.Good] = Math.Round(cap * (0.6 + 0.35 * rng.NextDouble()));
            }
            // Use: the city's own factories' inputs, households' finished goods, and a little other business use.
            var use = p.Goods.ToDictionary(g => g.Id, g => people[c] * g.HouseholdUsePerPerson + (rng.Next(3) == 0 ? rng.Next(0, 200) : 0));
            foreach (var ind in p.Industries.Where(i => output.ContainsKey(i.Good)))
                foreach (var kv in ind.InputsPerUnit) use[kv.Key] += output[ind.Good] * kv.Value;
            foreach (var g in p.Goods)
            {
                if (output.TryGetValue(g.Id, out var made)) city.Resource(g.Id, made, Math.Round(use[g.Id]), capacity[g.Id].Capacity, capacity[g.Id].Companies);
                else if (use[g.Id] > 0) city.Resource(g.Id, 0, Math.Round(use[g.Id]), null, 0);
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
        region.WorldGateway("c0", "oc-road", TransportMode.Road, rng.Next(20, 400));   // at least one port
        if (rng.Next(2) == 0) region.WorldGateway($"c{n - 1}", "oc-road", TransportMode.Road, rng.Next(20, 400));
        AddShopsAndOffices(region, seed, people);
        AddVisiting(region, seed);
        return region;
    }

    /// <summary>Step 9e, with its own generator: visiting rates from quiet to busy (up to 5% of residents on a day trip and
    /// 1% away overnight every day, trips up to 200 km, tourists up to 3% of the shops' capacity, a visitor taking up to a
    /// whole unit of a link's room).</summary>
    private static void AddVisiting(RegionScenario region, int seed)
    {
        var rng = new Random(seed + 97_000);
        T Pick<T>(params T[] values) => values[rng.Next(values.Length)];
        region.Manifest.Parameters.Visits = new VisitRule
        {
            DayTripShare = Pick(0.01, 0.02, 0.05), OvernightShare = Pick(0.001, 0.002, 0.01), TripMaxKm = Pick(60.0, 100.0, 200.0),
            DistanceDecayKm = Pick(25.0, 50.0, 100.0), TouristRate = Pick(0.0, 0.01, 0.03), TripLoad = Pick(0.2, 0.5, 1.0),
        };
    }

    /// <summary>Step 9d, with its own generator: the full default settings (shops, offices, office services used by the
    /// factories), and one or two office cities that together make about what the region uses (80% to 120%), each at
    /// 60% to 95% of its capacity. Every city reports its use of office services: households and its factories' inputs.</summary>
    private static void AddShopsAndOffices(RegionScenario region, int seed, double[] people)
    {
        var rng = new Random(seed + 95_000);
        var full = RegionDefaults.Chains();
        var p = region.Manifest.Parameters;
        p.Goods.Add(full.Goods.Single(g => g.Id == RegionDefaults.Services));
        p.Goods.Add(full.Goods.Single(g => g.Id == RegionDefaults.OfficeServices));
        foreach (var i in p.Industries)
            if (full.Industries.Single(x => x.Id == i.Id).InputsPerUnit.TryGetValue(RegionDefaults.OfficeServices, out var perUnit))
                i.InputsPerUnit[RegionDefaults.OfficeServices] = perUnit;
        p.Industries.Add(full.Industries.Single(i => i.Id == "shops"));
        var offices = full.Industries.Single(i => i.Id == "offices");
        p.Industries.Add(offices);
        var good = p.Goods.Single(g => g.Id == RegionDefaults.OfficeServices);

        var snapshots = region.LatestSnapshots.OrderBy(s => s.CityId, StringComparer.Ordinal).ToList();
        var use = snapshots.Select((s, c) => people[c] * good.HouseholdUsePerPerson + s.Resources.Sum(r =>
            (r.RealizedOutputPerGameDay ?? 0) * (p.Industries.FirstOrDefault(i => i.Good == r.ResourceId)?.InputsPerUnit.TryGetValue(good.Id, out var x) == true ? x : 0))).ToArray();
        var hosts = new SortedSet<int> { rng.Next(snapshots.Count) };
        if (rng.Next(2) == 0) hosts.Add(rng.Next(snapshots.Count));
        var made = use.Sum() * (0.8 + 0.4 * rng.NextDouble()) / hosts.Count;
        for (var c = 0; c < snapshots.Count; c++)
        {
            double output = 0, capacity = 0; int companies = 0;
            if (hosts.Contains(c))
            {
                var utilisation = 0.6 + 0.35 * rng.NextDouble();
                companies = Math.Max(1, (int)Math.Round(made / utilisation / offices.CapacityPerCompany));
                capacity = companies * offices.CapacityPerCompany;
                output = Math.Round(Math.Min(made, capacity));
            }
            snapshots[c].Resources.Add(new ResourceObservation
            {
                ResourceId = good.Id, RealizedOutputPerGameDay = output, InputUsePerGameDay = Math.Round(use[c], 1),
                CapacityEstimatePerGameDay = capacity > 0 ? capacity : null, ProducerCompanyCount = companies,
            });
            snapshots[c].Resources.Sort((a, b) => string.CompareOrdinal(a.ResourceId, b.ResourceId));
        }
    }
}
