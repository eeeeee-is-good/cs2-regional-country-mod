using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using Regions.Contracts;
using Regions.Playground;
using Xunit;
using Xunit.Abstractions;
using Pg = Regions.Playground.Playground;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: every setting at its extremes. Each number in the settings (found by reflection, in a fixed order) is set to
/// 0, 1e9, -1, NaN and +Infinity (ints: 0, 1e9, -1) in the "chains" example as the sandbox opens it (scarcity and
/// congestion on), with a tariff and visiting. Each case must either be refused before anything runs, with a message
/// that names the setting, or play a year with a city loaded and stay sane: every number finite and not negative, prices
/// below a ceiling worked out from the settings (the dearest offer any route could make), output within capacity.
/// Hand-written cases cover lists and references: missing blocks, empty lists, a good no industry makes, an industry
/// whose good is missing, a people group removed, inputs that name unknown goods.
/// </summary>
public class SettingsExtremesTests
{
    private readonly ITestOutputHelper _out;
    public SettingsExtremesTests(ITestOutputHelper output) => _out = output;

    /// <summary>One number in the settings: where it is (as SettingsCheck names it) and how to set it.</summary>
    public sealed class Leaf
    {
        public Leaf(string path, Type type, Action<double> set) { Path = path; Type = type; Set = set; }
        public string Path { get; }
        public Type Type { get; }
        public Action<double> Set { get; }
    }

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name.Substring(1);

    private static string? KeyOf(object item)
    {
        foreach (var name in new[] { "Id", "Mode", "ResourceId" })
            if (item.GetType().GetProperty(name)?.GetValue(item) is object key) return key.ToString();
        return null;
    }

    /// <summary>Every number in a settings object, in declaration order (lists by their items' ids, dictionaries by key).</summary>
    public static List<Leaf> Leaves(ModelParameters settings)
    {
        var leaves = new List<Leaf>();
        Walk(settings, "", leaves);
        return leaves;
    }

    private static void Walk(object obj, string path, List<Leaf> leaves)
    {
        foreach (var p in obj.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.CanWrite && p.GetIndexParameters().Length == 0).OrderBy(p => p.MetadataToken))
        {
            var name = (path.Length > 0 ? path + "." : "") + Camel(p.Name);
            var t = p.PropertyType;
            var value = p.GetValue(obj);
            if (t == typeof(double) || t == typeof(double?))
                leaves.Add(new Leaf(name, typeof(double), x => p.SetValue(obj, x)));
            else if (t == typeof(int))
                leaves.Add(new Leaf(name, typeof(int), x => p.SetValue(obj, (int)x)));
            else if (value is Dictionary<string, double> dict)
                foreach (var key in dict.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList())
                    leaves.Add(new Leaf($"{name}[{key}]", typeof(double), x => dict[key] = x));
            else if (value is IList list && t.IsGenericType && t.GetGenericArguments()[0].IsClass)
                foreach (var item in list)
                    Walk(item!, $"{name}[{KeyOf(item!)}]", leaves);
            else if (value != null && t.IsClass && t.Namespace == typeof(ModelParameters).Namespace)
                Walk(value, name, leaves);
        }
    }

    /// <summary>The "chains" example as the sandbox opens it, with a steel tariff and the default visiting.</summary>
    public static PlaygroundModel Chains()
    {
        var model = Pg.FromScenario(Simulator.Scenarios.Build("chains"));
        model.Settings.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 10, SpecificPerUnit = 2 });
        return model;
    }

    private static readonly double[] DoubleValues = { 0, 1e9, -1, double.NaN, double.PositiveInfinity };
    private static readonly double[] IntValues = { 0, 1e9, -1 };

    /// <summary>The dearest price any offer of a good could make with these settings: the dearer of a region producer at
    /// its highest scarcity price, the world with its tariff, and the export price, plus every link's and the dearest
    /// world connection's freight at the congestion ceiling.</summary>
    public static double Ceiling(PlaygroundModel model, GoodDefinition good)
    {
        var s = model.Settings;
        double Freight(TransportMode mode, double km) =>
            s.ModeCosts.Where(c => c.Mode == mode).Select(c => c.FixedCost + c.CostPerKm * km).DefaultIfEmpty(0).Max();
        var freight = model.Links.Sum(l => Freight(l.Mode, l.DistanceKm))
                      + model.Cities.Where(c => c.WorldGatewayKm != null).Select(c => Freight(TransportMode.Road, c.WorldGatewayKm!.Value)).DefaultIfEmpty(0).Max();
        var tariff = s.ImportTariffs.Where(t => t.ResourceId == good.Id).Sum(t => good.WorldPrice * t.AdValoremPercent / 100 + t.SpecificPerUnit);
        var premium = s.Scarcity == null ? 0 : good.ProducerPrice * s.Scarcity.MaxPremium;
        var top = Math.Max(Math.Max(good.ProducerPrice + premium, good.WorldPrice + tariff), good.ExportPrice ?? good.ProducerPrice);
        return (top + (s.Congestion?.MaxMultiplier ?? 1) * freight) * (1 + 1e-9) + 1e-6;
    }

    /// <summary>Starts the model in the sandbox, loads a city and plays <paramref name="days"/>. Returns null when it ran
    /// sanely; otherwise what went wrong. A refusal at the start is fine when one of its messages names
    /// <paramref name="setting"/> (prefix and name, e.g. "goods[Steel]" and "priceSensitivity"); null = any refusal is fine.</summary>
    public static string? Run(PlaygroundModel model, int days, string? setting, bool mustRun = false, string city = "carford",
                              string? switchTo = "ironvale")
    {
        try
        {
            Pg.Analyze(model);   // must not throw, whatever it reports
            var start = Pg.Play(new PlayRequest { Action = "start", Model = model });
            if (start.Errors.Count > 0)
            {
                if (mustRun) return "refused: " + string.Join("; ", start.Errors);
                if (setting == null) return null;
                var dot = setting.LastIndexOf('.');
                var (prefix, name) = dot < 0 ? ("", setting) : (setting.Substring(0, dot), setting.Substring(dot + 1));
                return start.Errors.Any(e => e.Contains(prefix, StringComparison.Ordinal) && e.Contains(name, StringComparison.Ordinal))
                    ? null : "refused without naming the setting: " + string.Join("; ", start.Errors);
            }
            var world = start.World;
            var load = Pg.Play(new PlayRequest { Action = "load", World = world, City = city });
            if (load.Errors.Count > 0) return "load: " + string.Join("; ", load.Errors);
            var ceilings = model.Settings.Goods.ToDictionary(g => g.Id, g => Ceiling(model, g));
            // Half the days in the first city, then a switch (save, close, load with catch-up) and the rest in another.
            var segments = days <= 1 ? new[] { days } : new[] { days / 2, days - days / 2 };
            for (var k = 0; k < segments.Length; k++)
            {
                if (k > 0 && switchTo != null)
                {
                    var sw = Pg.Play(new PlayRequest { Action = "switch", World = world, City = switchTo });
                    if (sw.Errors.Count > 0) return "switch: " + string.Join("; ", sw.Errors);
                }
                if (segments[k] == 0) continue;
                var done = k * segments[0];
                var play = Pg.Play(new PlayRequest { Action = "play", World = world, Days = segments[k] });
                if (play.Errors.Count > 0) return $"play from day {done}: " + string.Join("; ", play.Errors);
                foreach (var d in play.Days)
                    foreach (var c in d.Cities)
                    {
                        var where = $"day {d.Day} {c.CityId}/{c.Good}";
                        foreach (var (field, v) in new[] { ("buyTarget", c.BuyTarget), ("buyApplied", c.BuyApplied), ("sellApplied", c.SellApplied),
                                                           ("regionBuy", c.RegionBuy), ("regionSell", c.RegionSell), ("output", c.Output), ("use", c.Use),
                                                           ("capacity", c.Capacity), ("companies", c.Companies), ("population", c.Population),
                                                           ("homes", c.Homes), ("zonedHomes", c.ZonedHomes), ("unemployment", c.Unemployment),
                                                           ("commutersIn", c.CommutersIn), ("shopJobs", c.ShopJobs), ("serviceJobs", c.ServiceJobs),
                                                           ("visitorsIn", c.VisitorsIn), ("touristsIn", c.TouristsIn), ("visitorsOut", c.VisitorsOut) })
                            if (v is double x && !(double.IsFinite(x) && x >= -1e-6)) return $"{where}: {field} = {x}";
                        foreach (var (field, v) in new[] { ("demandR", c.DemandResidential), ("demandC", c.DemandCommercial),
                                                           ("demandI", c.DemandIndustrial), ("demandO", c.DemandOffice) })
                            if (v is double x && !(double.IsFinite(x) && Math.Abs(x) <= 100 + 1e-6)) return $"{where}: {field} = {x}";
                        foreach (var (field, v) in new[] { ("buyTarget", c.BuyTarget), ("regionBuy", c.RegionBuy), ("regionSell", c.RegionSell) })
                            if (v is double x && x > ceilings[c.Good]) return $"{where}: {field} {x} above the ceiling {ceilings[c.Good]}";
                        if (!c.Loaded && c.BuyApplied is double b && b > ceilings[c.Good]) return $"{where}: buyApplied {b} above the ceiling {ceilings[c.Good]}";
                        if (c.Output is double o && c.Capacity is double cap && o > cap * (1 + 1e-9) + 1e-6) return $"{where}: output {o} above capacity {cap}";
                        if (c.Unemployment is double u && u > 100 + 1e-6) return $"{where}: unemployment {u}%";
                    }
            }
            return null;
        }
        catch (Exception ex)
        {
            return $"crashed: {ex.GetType().Name}: {ex.Message.Split('\n')[0]} at {ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}";
        }
    }

    public static IEnumerable<object[]> Blocks() => new[]
    {
        "goods", "industries", "peopleGroups", "modeCosts", "importTariffs", "scarcity", "congestion", "prices", "economy", "people", "visits",
        "effects", "catchUp", "game",
    }.Select(b => new object[] { b });

    /// <summary>Every number of one settings block at each extreme, for a year (the blocks run in parallel inside).</summary>
    [Theory]
    [MemberData(nameof(Blocks))]
    public void Every_setting_at_its_extremes_is_refused_by_name_or_stays_sane_for_a_year(string block)
    {
        var paths = Leaves(Chains().Settings).Where(l => l.Path == block || l.Path.StartsWith(block + ".") || l.Path.StartsWith(block + "["))
            .Select(l => (l.Path, l.Type)).ToList();
        Assert.NotEmpty(paths);
        var cases = paths.SelectMany(p => (p.Type == typeof(int) ? IntValues : DoubleValues).Select(v => (p.Path, Value: v))).ToList();
        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(cases, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, c =>
        {
            var model = Chains();
            Leaves(model.Settings).Single(l => l.Path == c.Path).Set(c.Value);
            // No setting means anything below 0, NaN or infinite: those must be refused, by name, before anything runs.
            var mustRefuse = !(c.Value >= 0) || double.IsInfinity(c.Value);
            if (mustRefuse)
            {
                var start = Pg.Play(new PlayRequest { Action = "start", Model = model });
                if (start.Errors.Count == 0) failures.Add($"{c.Path} = {c.Value}: not refused");
                else if (Run(model, 0, c.Path) is string named) failures.Add($"{c.Path} = {c.Value}: {named}");
                return;
            }
            if (Run(model, 360, c.Path) is string problem) failures.Add($"{c.Path} = {c.Value}: {problem}");
        });
        _out.WriteLine($"{block}: {cases.Count} cases");
        var sorted = failures.OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.True(sorted.Count == 0, $"{sorted.Count} of {cases.Count} cases failed:\n" + string.Join("\n", sorted.Take(60)));
    }

    /// <summary>Lists and references: each change is refused with a message naming what is wrong (the expected text), or
    /// (expected null) plays a year sanely.</summary>
    public static IEnumerable<object?[]> ListCases() => new (string Name, Action<ModelParameters> Edit, string? Refusal)[]
    {
        ("a good no industry makes and nobody uses", s => s.Goods.Add(new GoodDefinition { Id = "Gold", Name = "Gold", ProducerPrice = 500, WorldPrice = 600, Modes = { TransportMode.Road } }), null),
        ("an industry whose good is missing", s => s.Goods.RemoveAll(g => g.Id == "Plastics"), "makes 'Plastics', which is not in the goods list"),
        ("an input that names an unknown good", s => s.Industries.Single(i => i.Id == "car-factory").InputsPerUnit["Rubber"] = 1, "'Rubber' is not in the goods list"),
        ("a people group removed with its jobs", s =>
        {
            s.PeopleGroups.RemoveAll(g => g.Id == "graduate");
            foreach (var i in s.Industries) i.JobsPerUnit.Remove("graduate");
        }, null),
        ("a people group removed but still employed", s => s.PeopleGroups.RemoveAll(g => g.Id == "graduate"), "'graduate' is not a people group"),
        ("no people groups at all, nor jobs", s => { s.PeopleGroups.Clear(); foreach (var i in s.Industries) i.JobsPerUnit.Clear(); }, null),
        ("no industries at all", s => s.Industries.Clear(), null),
        ("two industries make the same good", s => s.Industries.Add(new IndustryDefinition { Id = "mini-mill", Name = "Mini mill", Good = "Steel", CapacityPerCompany = 50, JobsPerUnit = { ["basic"] = 1 } }), null),
        ("an industry that uses its own good", s => s.Industries.Single(i => i.Id == "steel-mill").InputsPerUnit["Steel"] = 0.1, null),
        ("a good with no transport modes", s => s.Goods.Single(g => g.Id == "Food").Modes.Clear(), null),
        ("visiting spends on a traded good", s => s.Visits!.Good = "Food", null),
        ("visiting off (no good)", s => s.Visits!.Good = "", null),
        ("visiting switched off (null)", s => s.Visits = null, null),
        ("no scarcity and no congestion", s => { s.Scarcity = null; s.Congestion = null; }, null),
        ("a duplicate good", s => s.Goods.Add(s.Goods.Single(g => g.Id == "Ore")), "goods[Ore]: duplicate"),
        ("a duplicate industry", s => s.Industries.Add(s.Industries.Single(i => i.Id == "farm")), "industries[farm]: empty or duplicate id"),
        ("a local and weightless good", s => s.Goods.Single(g => g.Id == "Services").Weightless = true, "cannot be both local"),
        ("household use of a part", s => s.Goods.Single(g => g.Id == "Steel").HouseholdUsePerPerson = 0.1, "goods[Steel].householdUsePerPerson"),
        ("industry jobs missing (null)", s => s.Industries.Single(i => i.Id == "farm").JobsPerUnit = null!, "industries[farm].jobsPerUnit is missing"),
        ("industry inputs missing (null)", s => s.Industries.Single(i => i.Id == "farm").InputsPerUnit = null!, "industries[farm].inputsPerUnit is missing"),
        ("goods list missing (null)", s => s.Goods = null!, "goods is missing"),
        ("an empty entry in the industries", s => s.Industries.Add(null!), "industries: an entry is empty"),
        ("economy missing", s => s.Economy = null!, "economy is missing"),
        ("people rules missing", s => s.People = null!, "people is missing"),
        ("price rule missing", s => s.Prices = null!, "prices is missing"),
        ("effects missing", s => s.Effects = null!, "effects is missing"),
        ("catch-up rules missing", s => s.CatchUp = null!, "catchUp is missing"),
        ("game rules missing", s => s.Game = null!, "game is missing"),
        ("mode costs missing", s => s.ModeCosts = null!, "modeCosts is missing"),
        ("no mode costs at all", s => s.ModeCosts.Clear(), null),
    }.Select(c => new object?[] { c.Name, c.Edit, c.Refusal });

    [Theory]
    [MemberData(nameof(ListCases))]
    public void Lists_and_references_are_refused_by_name_or_run(string name, Action<ModelParameters> edit, string? refusal)
    {
        var model = Chains();
        edit(model.Settings);
        if (refusal == null)
        {
            Assert.True(Run(model, 360, null, mustRun: true) is not string problem, $"{name}: {Run(model, 360, null, mustRun: true)}");
            return;
        }
        var errors = Pg.Play(new PlayRequest { Action = "start", Model = model }).Errors;
        Assert.True(errors.Any(e => e.Contains(refusal)), $"{name}: expected '{refusal}', got: {string.Join("; ", errors)}");
        Assert.Contains(refusal, string.Join("; ", Pg.Analyze(model).Errors));
    }

    /// <summary>Found by the sweep (finite, so not a failure there, but wrong): with a good whose producer price is 0, the
    /// industry making it read its margin as 0 / tiny and stopped, and its households reacted to 0 against 0 as to a huge
    /// change (food use fell from 500 to about 2). A price that was 0 and stays 0 is no change.</summary>
    [Fact]
    public void A_free_good_keeps_its_use_and_its_output()
    {
        var s = Simulator.Scenarios.Build("chains");
        s.Manifest.Parameters.Goods.Single(g => g.Id == "Food").ProducerPrice = 0;
        var play = Simulator.PlaySession.Start(new MemoryRegionStorage(), new Simulator.GameSaves(), s.Manifest, s.LatestSnapshots);
        var start = play.Storage.ReadEstimate("millbrook")!;
        var (use, output) = (start.Uses["Food"].HouseholdUse, start.Output("Food"));
        play.Load("carford");
        play.Play(60);
        var end = play.Storage.ReadEstimate("millbrook")!;
        Assert.InRange(end.Uses["Food"].HouseholdUse, 0.8 * use, 1.2 * use);
        Assert.InRange(end.Output("Food"), 0.8 * output, 1.2 * output);
    }

    /// <summary>The mod itself refuses settings it cannot run on (a region file edited by hand), before writing anything.</summary>
    [Fact]
    public void The_mod_refuses_bad_settings_before_writing_anything()
    {
        var scenario = Simulator.Scenarios.Build("chains");
        scenario.Manifest.Parameters.People.CommuterLoad = double.NaN;
        var storage = new MemoryRegionStorage();
        var ex = Assert.Throws<Regions.Engine.RegionStateException>(() =>
            Simulator.PlaySession.Start(storage, new Simulator.GameSaves(), scenario.Manifest, scenario.LatestSnapshots));
        Assert.Contains(ex.Problems, p => p.Contains("people.commuterLoad"));
        Assert.Empty(storage.Cities);
        Assert.Empty(storage.Estimates);

        // A region running already: the settings are damaged in its file; the next day stops with the reason.
        var good = Simulator.Scenarios.Build("chains");
        var play = Simulator.PlaySession.Start(storage = new MemoryRegionStorage(), new Simulator.GameSaves(), good.Manifest, good.LatestSnapshots);
        play.Load("carford");
        play.Play(2);
        storage.Region.Parameters.Effects.MaxPriceChange = -1;
        var clock = play.Clock.Day;
        Assert.Contains(Assert.Throws<Regions.Engine.RegionStateException>(() => play.Play(1)).Problems, p => p.Contains("effects.maxPriceChange"));
        Assert.Equal(clock, play.Clock.Day);
    }

    [Fact]
    public void The_settings_walk_finds_every_block_and_list()
    {
        var paths = Leaves(Chains().Settings).Select(l => l.Path).ToList();
        foreach (var p in new[] { "goods[Steel].producerPrice", "goods[Cars].exportPrice", "industries[car-factory].inputsPerUnit[Plastics]",
                                  "industries[farm].jobsPerUnit[basic]", "peopleGroups[graduate].defaultPopulation", "modeCosts[Rail].capacityPerDay",
                                  "importTariffs[Steel].specificPerUnit", "scarcity.maxPremium", "congestion.power", "prices.maxStepFraction",
                                  "economy.salesHeadroom", "people.commuterLoad", "visits.tripLoad", "effects.maxPriceChange", "catchUp.spreadDays",
                                  "game.emigrationRate" })
            Assert.Contains(p, paths);
        Assert.Equal(paths.Count, paths.Distinct().Count());
    }
}
