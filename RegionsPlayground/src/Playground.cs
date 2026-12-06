using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;

namespace Regions.Playground;

/// <summary>One supplier's supply/demand market, made JSON-safe (no infinities).</summary>
public sealed class PlaygroundMarket
{
    public string CityId { get; set; } = "";
    public double BasePrice { get; set; }
    public double SpareSupply { get; set; }
    public double Slope { get; set; }
    public double Cap { get; set; }
    public double Premium { get; set; }
    public double GatePrice { get; set; }
    public double Load { get; set; }
    public double Pressure { get; set; }
    public List<PlaygroundBuyer> Buyers { get; set; } = new();
}

public sealed class PlaygroundBuyer
{
    public string CityId { get; set; } = "";
    public double Demand { get; set; }
    /// <summary>null = no other option at any price.</summary>
    public double? SwitchPrice { get; set; }
    public BuyerStatus Status { get; set; }
}

/// <summary>One city and one good.</summary>
public sealed class GoodAnalysis
{
    /// <summary>What the city needs per day (use - output, both known); 0 otherwise.</summary>
    public double Demand { get; set; }
    public QuoteResult? Quote { get; set; }
    /// <summary>The city as a supplier: its spare, or why it cannot sell.</summary>
    public double? EffectiveOffer { get; set; }
    public ExcludedReason? SupplyExcluded { get; set; }
    public string SupplyNote { get; set; } = "";
}

public sealed class Analysis
{
    /// <summary>Invalid input. When not empty, nothing else is filled in.</summary>
    public List<string> Errors { get; set; } = new();
    /// <summary>By city id, then good id.</summary>
    public Dictionary<string, Dictionary<string, GoodAnalysis>> Cities { get; set; } = new();
    /// <summary>By good id: per supplier, when scarcity pricing is on.</summary>
    public Dictionary<string, List<PlaygroundMarket>> Markets { get; set; } = new();
    public string EngineVersion { get; set; } = LandedCostEngine.EngineVersion;
}

/// <summary>
/// Bridge between the sandbox model and the real engine and simulator. Each city becomes a synthetic city with one
/// transport gate per mode it uses ("oc-road", "oc-rail", ...) plus "oc-world" for its world connection, publishing one
/// snapshot. Nothing here re-implements pricing: every number shown comes from the engine and the simulator.
/// </summary>
public static class Playground
{
    private const string WorldGate = "oc-world";

    /// <summary>The model's defaults, with scarcity pricing switched on so supply and demand matter.</summary>
    public static ModelParameters DefaultSettings()
    {
        var s = RegionDefaults.Parameters();
        s.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        return s;
    }

    public static PlaygroundModel Empty() => new() { Settings = DefaultSettings() };

    private static string Gate(TransportMode mode) => "oc-" + mode.ToString().ToLowerInvariant();

    public static RegionState ToState(PlaygroundModel model)
    {
        var manifest = new RegionManifest { RegionId = "sandbox", Parameters = model.Settings };

        foreach (var c in model.Cities)
            manifest.Cities.Add(new CityEntry
            {
                CityId = c.Id,
                DisplayName = string.IsNullOrWhiteSpace(c.Name) ? c.Id : c.Name,
                Placement = new Placement { OriginXMetres = c.X * 1000, OriginYMetres = c.Y * 1000, SizeXMetres = 14336, SizeYMetres = 14336 },
            });

        foreach (var l in model.Links)
            manifest.Links.Add(new LinkEntry
            {
                LinkId = l.Id,
                A = new EndpointRef { CityId = l.A, EndpointKey = Gate(l.Mode) },
                B = new EndpointRef { CityId = l.B, EndpointKey = Gate(l.Mode) },
                Mode = l.Mode,
                DistanceKm = l.DistanceKm,
                Bidirectional = !l.OneWay,
                Broken = l.Broken,
            });

        foreach (var c in model.Cities.Where(c => c.WorldGatewayKm != null))
            manifest.WorldGateways.Add(new WorldGateway { CityId = c.Id, EndpointKey = WorldGate, Mode = TransportMode.Road, DistanceKm = c.WorldGatewayKm!.Value });

        var snapshots = new List<CitySnapshot>();
        foreach (var c in model.Cities)
        {
            var city = new SyntheticCity(c.Id);
            foreach (var mode in model.Links.Where(l => l.A == c.Id || l.B == c.Id).Select(l => l.Mode).Distinct())
                city.Gate(Gate(mode), mode);
            if (c.WorldGatewayKm != null) city.Gate(WorldGate, TransportMode.Road);
            foreach (var (good, f) in c.Goods)
                city.Resource(good, f.Output, f.InputUse, f.Capacity, f.Companies);
            snapshots.Add(city.Capture());
        }

        return new RegionState(manifest, snapshots);
    }

    /// <summary>The same region as ToState, as a simulator scenario (cities published in map order).</summary>
    public static RegionScenario ToScenario(PlaygroundModel model)
    {
        var state = ToState(model);
        var scenario = new RegionScenario("sandbox", "Region built in the sandbox");
        scenario.Manifest.RegionId = state.Manifest.RegionId;
        scenario.Manifest.Cities = state.Manifest.Cities;
        scenario.Manifest.Links = state.Manifest.Links;
        scenario.Manifest.WorldGateways = state.Manifest.WorldGateways;
        scenario.Manifest.Parameters = state.Manifest.Parameters;
        foreach (var snapshot in state.Snapshots) scenario.Publish(snapshot);
        return scenario;
    }

    /// <summary>Settings and map problems, in words. Empty when the region is usable.</summary>
    public static List<string> Problems(PlaygroundModel model)
    {
        if (model.Settings == null) return new() { "settings are missing" };
        var problems = SettingsCheck.Problems(model.Settings);
        if (problems.Count > 0) return problems;
        try { problems.AddRange(RegionStateValidator.Validate(ToState(model))); }
        catch (ArgumentException ex) { problems.Add(ex.Message); }
        foreach (var c in model.Cities)
            foreach (var good in c.Goods.Keys.Where(g => model.Settings.Goods.All(x => x.Id != g)))
                problems.Add($"cities[{c.Id}]: reports '{good}', which is not in the goods list");
        return problems;
    }

    public const int MaxPeriods = 500;

    /// <summary>
    /// Runs the map over time in the synthetic simulator: applied prices step toward the engine's targets and the cities
    /// react. Frozen cities play period 1, publish, then are closed. Synthetic results, not CS2.
    /// </summary>
    public static SimulationResult Simulate(SimulationRequest request)
    {
        var result = new SimulationResult();
        if (request.Periods < 1 || request.Periods > MaxPeriods) { result.Errors.Add($"periods must be 1 to {MaxPeriods}"); return result; }
        if (request.Shock is { } sh)
        {
            if (sh.AtPeriod < 1 || sh.AtPeriod > request.Periods) result.Errors.Add($"the change must happen in period 1 to {request.Periods}");
            foreach (var pct in new[] { sh.WorldPricePercent, sh.CapacityPercent, sh.UsePercent })
                if (!double.IsFinite(pct) || pct < -100 || pct > 1000) result.Errors.Add("changes must be between -100% and +1000%");
            if ((sh.CapacityPercent != 0 || sh.UsePercent != 0) && request.Model.Cities.All(c => c.Id != sh.CityId))
                result.Errors.Add("pick the city whose capacity or use changes");
            if (result.Errors.Count > 0) return result;
        }
        result.Errors.AddRange(Problems(request.Model));
        if (result.Errors.Count > 0) return result;
        var good = string.IsNullOrEmpty(request.Good) ? request.Model.Settings.Goods.FirstOrDefault()?.Id ?? "" : request.Good;
        if (request.Model.Settings.Goods.All(g => g.Id != good)) { result.Errors.Add($"'{good}' is not in the goods list"); return result; }
        result.Good = good;

        var sim = RegionSimulation.From(ToScenario(request.Model));
        if (request.People) PeopleDynamics.Attach(sim);
        var cities = request.Model.Cities.Select(c => c.Id).ToList();
        foreach (var name in SimulationResult.MetricNames)
            result.Metrics[name] = cities.ToDictionary(c => c, _ => new List<double?>());

        try
        {
            for (var i = 0; i < request.Periods; i++)
            {
                if (i == 1) foreach (var id in request.Frozen) sim.Frozen.Add(id); // loaded for period 1, then closed
                if (request.Shock is { } shock && shock.AtPeriod == i + 1) ApplyShock(sim, shock, good);
                var rec = sim.Step();
                result.Periods.Add(rec.Period);
                foreach (var c in cities)
                {
                    var s = sim.Signal(c, good);
                    var city = sim.City(c);
                    var makes = city.Industries.Values.Any(x => x.Good == good);
                    var uses = city.Uses.ContainsKey(good);
                    var people = city.People.Count > 0;
                    result.Metrics["buy"][c].Add(s?.Buy.Applied);
                    result.Metrics["buyTarget"][c].Add(s?.Buy.Target);
                    result.Metrics["sell"][c].Add(s?.Sell.Applied);
                    result.Metrics["output"][c].Add(makes ? city.Output(good) : null);
                    result.Metrics["use"][c].Add(uses ? city.Use(good) : null);
                    result.Metrics["capacity"][c].Add(makes ? city.Capacity(good) : null);
                    result.Metrics["companies"][c].Add(makes ? city.Companies(good) : null);
                    result.Metrics["population"][c].Add(people ? city.TotalPopulation : null);
                    result.Metrics["unemployment"][c].Add(people ? city.UnemploymentRate * 100 : null);
                    result.Metrics["commutersIn"][c].Add(people ? city.CommutersIn : null);
                }
            }
        }
        catch (RegionStateException ex) { result.Errors.AddRange(ex.Problems); }
        return result;
    }

    private static void ApplyShock(RegionSimulation sim, SimulationShock shock, string good)
    {
        foreach (var g in sim.Settings.Goods.Where(g => g.Id == good))
            g.WorldPrice *= 1 + shock.WorldPricePercent / 100;
        if (shock.CityId == null || !sim.Cities.TryGetValue(shock.CityId, out var city)) return;
        var capacity = 1 + shock.CapacityPercent / 100;   // a fire or new plants: companies, their buildings and output
        foreach (var ind in city.Industries.Values.Where(i => i.Good == good))
        {
            ind.Companies *= capacity; ind.Space *= capacity; ind.BaseOutput *= capacity;
        }
        var use = 1 + shock.UsePercent / 100;             // a recession or a boom in what the city uses
        if (city.Uses.TryGetValue(good, out var u))
        {
            u.BusinessUse *= use; u.HouseholdBaseUse *= use; u.InitialHouseholdUse *= use;
        }
    }

    public static Analysis Analyze(PlaygroundModel model)
    {
        var result = new Analysis();
        result.Errors.AddRange(Problems(model));
        if (result.Errors.Count > 0) return result;
        var state = ToState(model);
        var engine = new LandedCostEngine();
        try
        {
            foreach (var c in model.Cities)
            {
                var snapshot = state.Snapshots.First(s => s.CityId == c.Id);
                var goods = new Dictionary<string, GoodAnalysis>();
                foreach (var good in model.Settings.Goods)
                {
                    var analysis = new GoodAnalysis { Quote = engine.Quote(state, new QuoteRequest { DestCityId = c.Id, ResourceId = good.Id }) };
                    var obs = snapshot.Resources.FirstOrDefault(r => r.ResourceId == good.Id);
                    if (obs != null)
                    {
                        analysis.Demand = DemandRule.Deficit(obs) ?? 0;
                        var supply = SupplyRule.Evaluate(obs);
                        analysis.EffectiveOffer = supply.EffectiveOfferPerGameDay;
                        analysis.SupplyExcluded = supply.ExcludedReason;
                        analysis.SupplyNote = supply.Note;
                    }
                    goods[good.Id] = analysis;
                }
                result.Cities[c.Id] = goods;
            }
            foreach (var good in model.Settings.Goods)
                result.Markets[good.Id] = engine.Markets(state, good.Id).Select(m => new PlaygroundMarket
                {
                    CityId = m.CityId, BasePrice = m.BasePrice, SpareSupply = m.SpareSupply, Slope = m.PremiumSlope, Cap = m.MaxPremium,
                    Premium = m.Premium, GatePrice = m.GatePrice, Load = m.Load, Pressure = m.Pressure,
                    Buyers = m.Buyers.Select(b => new PlaygroundBuyer
                    {
                        CityId = b.CityId, Demand = b.Demand, Status = b.Status,
                        SwitchPrice = double.IsInfinity(b.SwitchPrice) ? null : b.SwitchPrice,
                    }).ToList(),
                }).ToList();
        }
        catch (RegionStateException ex)
        {
            result.Errors.AddRange(ex.Problems);
            result.Cities.Clear();
            result.Markets.Clear();
        }
        return result;
    }

    /// <summary>Converts a built-in scenario into an editable sandbox. Cities are laid out on a circle.</summary>
    public static PlaygroundModel FromScenario(RegionScenario scenario)
    {
        var m = scenario.Manifest;
        var settings = Clone(m.Parameters);
        // Examples without a scarcity rule open with the sandbox default switched on, so supply and demand matter.
        settings.Scarcity ??= DefaultSettings().Scarcity;
        var model = new PlaygroundModel { Settings = settings };
        var latest = scenario.LatestSnapshots.ToDictionary(s => s.CityId);
        var n = m.Cities.Count;
        for (var i = 0; i < n; i++)
        {
            var c = m.Cities[i];
            var angle = Math.PI + 2 * Math.PI * i / Math.Max(1, n);
            var city = new PlaygroundCity
            {
                Id = c.CityId,
                Name = c.DisplayName,
                X = Math.Round(500 + 280 * Math.Cos(angle)),
                Y = Math.Round(350 + 230 * Math.Sin(angle)),
                WorldGatewayKm = m.WorldGateways.FirstOrDefault(g => g.CityId == c.CityId)?.DistanceKm,
            };
            if (latest.TryGetValue(c.CityId, out var snapshot))
                foreach (var r in snapshot.Resources)
                    city.Goods[r.ResourceId] = new PlaygroundGood
                    {
                        Output = r.RealizedOutputPerGameDay, InputUse = r.InputUsePerGameDay,
                        Capacity = r.CapacityEstimatePerGameDay, Companies = r.ProducerCompanyCount,
                    };
            model.Cities.Add(city);
        }
        foreach (var l in m.Links)
            model.Links.Add(new PlaygroundLink
            {
                Id = l.LinkId, A = l.A.CityId, B = l.B.CityId, Mode = l.Mode, DistanceKm = l.DistanceKm, AutoDistance = false,
                OneWay = !l.Bidirectional, Broken = l.Broken,
            });
        return model;
    }

    /// <summary>A deep copy, so editing the sandbox never changes a built-in scenario.</summary>
    private static ModelParameters Clone(ModelParameters p) =>
        System.Text.Json.JsonSerializer.Deserialize<ModelParameters>(System.Text.Json.JsonSerializer.Serialize(p))!;
}

/// <summary>One change during a run: the world price of the chosen good, and one city's capacity and use of it, scale by a percentage.</summary>
public sealed class SimulationShock
{
    public int AtPeriod { get; set; } = 10;
    public double WorldPricePercent { get; set; }
    public string? CityId { get; set; }
    public double CapacityPercent { get; set; }
    public double UsePercent { get; set; }
}

public sealed class SimulationRequest
{
    public PlaygroundModel Model { get; set; } = new();
    public int Periods { get; set; } = 40;
    public bool People { get; set; }
    public List<string> Frozen { get; set; } = new();
    public SimulationShock? Shock { get; set; }
    /// <summary>The good to chart and to apply the change to; empty = the first good.</summary>
    public string Good { get; set; } = "";
}

/// <summary>Per metric, per city, one value per period (null when it does not apply). Synthetic, not CS2.</summary>
public sealed class SimulationResult
{
    public static readonly string[] MetricNames = { "buy", "buyTarget", "sell", "output", "use", "capacity", "companies", "population", "unemployment", "commutersIn" };
    public List<string> Errors { get; set; } = new();
    public string Good { get; set; } = "";
    public List<int> Periods { get; set; } = new();
    public Dictionary<string, Dictionary<string, List<double?>>> Metrics { get; set; } = new();
}
