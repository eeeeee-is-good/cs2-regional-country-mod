using Regions.Contracts;
using Regions.Engine;
using Regions.Mod;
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
    /// <summary>Where it buys this good, when from more than one place: shares that add up to 1.</summary>
    public IReadOnlyList<SourceShare> Sources { get; set; } = Array.Empty<SourceShare>();
    /// <summary>The city as a supplier: its spare, or why it cannot sell.</summary>
    public double? EffectiveOffer { get; set; }
    public ExcludedReason? SupplyExcluded { get; set; }
    public string SupplyNote { get; set; } = "";
    /// <summary>When the city makes this good: what its inputs cost per unit made, against what it sells for.</summary>
    public List<ProductionCost> Production { get; set; } = new();
    /// <summary>The city's figures for this good on day 0, as the sandbox worked them out from its population where the
    /// map leaves them empty (Playground.Snapshot); null = the city does not take part in it.</summary>
    public double? Output { get; set; }
    public double? Use { get; set; }
    public double? Capacity { get; set; }
    public double? Companies { get; set; }
}

/// <summary>One industry in one city: its inputs per unit made at today's prices (the engine's first targets), and what
/// it sells for. The margin, selling price minus input cost, is what its output follows (GoodsDynamics).</summary>
public sealed class ProductionCost
{
    public string IndustryId { get; set; } = "";
    public string IndustryName { get; set; } = "";
    public double Output { get; set; }
    /// <summary>Its selling price: the producer price, a scarcity price, or the average with the export price.</summary>
    public double? SellsFor { get; set; }
    public List<InputCost> Inputs { get; set; } = new();
    public double InputCost => Inputs.Sum(i => i.Cost);
}

/// <summary>One city as the mod would estimate it on day 0 (step 9d): its people, zoned and built land per zone, local
/// jobs and its ESTIMATED demand per zone.</summary>
public sealed class CityEstimate
{
    public double Population { get; set; }
    public double Homes { get; set; }
    public double ZonedHomes { get; set; }
    /// <summary>Zoned land per zone, in company slots, with the defaults filled in.</summary>
    public ZoneFigures Zoned { get; set; } = new();
    /// <summary>Built land per zone: the companies of each zone's industries (shops included).</summary>
    public ZoneFigures Built { get; set; } = new();
    /// <summary>An estimate, -100 to 100 (PeopleDynamics.Demand), never the game's.</summary>
    public ZoneDemand Demand { get; set; } = new();
    public double ShopJobs { get; set; }
    public double ServiceJobs { get; set; }
    public double Unemployment { get; set; }
    /// <summary>Visiting per day (step 9e), ESTIMATES: residents of the other cities visiting, tourists from abroad,
    /// residents away visiting other cities, and what visitors spend here and residents spend away (units of the visit
    /// good). Nobody moves.</summary>
    public double VisitorsIn { get; set; }
    public double TouristsIn { get; set; }
    public double VisitorsOut { get; set; }
    public double VisitorSpending { get; set; }
    public double SpendingAway { get; set; }
}

public sealed class Analysis
{
    /// <summary>Invalid input. When not empty, nothing else is filled in.</summary>
    public List<string> Errors { get; set; } = new();
    /// <summary>By city id, then good id.</summary>
    public Dictionary<string, Dictionary<string, GoodAnalysis>> Cities { get; set; } = new();
    /// <summary>By good id: per supplier, when scarcity pricing is on.</summary>
    public Dictionary<string, List<PlaygroundMarket>> Markets { get; set; } = new();
    /// <summary>How busy each link (by link id) and world connection (by city id) is, all goods together.</summary>
    public Dictionary<string, LinkLoad> Links { get; set; } = new();
    public Dictionary<string, GatewayLoad> WorldConnections { get; set; } = new();
    /// <summary>By city id: the city as the mod would estimate it on day 0 (people, land, demand).</summary>
    public Dictionary<string, CityEstimate> Estimates { get; set; } = new();
    /// <summary>By link id: visitors a day on it on day 0 (step 9e), an estimate. During play they add to the link's
    /// traffic (visits.tripLoad each); the day-0 prices above leave them out, as they leave out commuters.</summary>
    public Dictionary<string, double> LinkVisitors { get; set; } = new();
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

    /// <summary>The model's defaults, with scarcity pricing and congestion switched on so supply, demand and busy roads matter.</summary>
    public static ModelParameters DefaultSettings()
    {
        var s = RegionDefaults.Parameters();
        s.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        s.Congestion = new CongestionRule();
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
                CapacityPerDay = l.CapacityPerDay,
            });

        foreach (var c in model.Cities.Where(c => c.WorldGatewayKm != null))
            manifest.WorldGateways.Add(new WorldGateway
            {
                CityId = c.Id, EndpointKey = WorldGate, Mode = TransportMode.Road, DistanceKm = c.WorldGatewayKm!.Value, CapacityPerDay = c.WorldCapacityPerDay,
            });

        var snapshots = new List<CitySnapshot>();
        foreach (var c in model.Cities)
        {
            var city = new SyntheticCity(c.Id);
            foreach (var mode in model.Links.Where(l => l.A == c.Id || l.B == c.Id).Select(l => l.Mode).Distinct())
                city.Gate(Gate(mode), mode);
            if (c.WorldGatewayKm != null) city.Gate(WorldGate, TransportMode.Road);
            snapshots.Add(Snapshot(city, c, model.Settings));
        }

        return new RegionState(manifest, snapshots);
    }

    /// <summary>
    /// A city's figures, worked out from its population where the map leaves them empty (empty is not unknown in the
    /// sandbox; a figure the map gives is used as it is):
    ///   - capacity = companies x the industry's capacity per company;
    ///   - output on day 0 = capacity x the share of it the city's workers can staff (GoodsDynamics.StaffedShare);
    ///   - use = population x (householdUsePerPerson + businessUsePerPerson) + what its own factories use as inputs.
    /// A city with any figure worked out uses every good people or businesses use per person (other than the shops'
    /// goods: shops are set up from its residents' spending) and every input of its factories, and always has people.
    /// After day 0 everything follows the population: households follow spending, other businesses' use follows the
    /// people (GoodsDynamics.FollowPopulation), output follows the workers.
    /// </summary>
    public static CitySnapshot Snapshot(SyntheticCity city, PlaygroundCity c, ModelParameters settings)
    {
        var tied = c.Goods.Values.Any(f => f.InputUse == null || f.Output == null || f.Capacity == null && f.Companies != null)
                   || c.Goods.Count == 0;
        if (!tied)
        {
            foreach (var (good, f) in c.Goods) city.Resource(good, f.Output, f.InputUse, f.Capacity, f.Companies);
            return Finish(city.Capture());
        }

        var gates = city.Capture().OutsideConnections;
        var population = c.Population ?? settings.PeopleGroups.Sum(g => g.DefaultPopulation);
        var goods = c.Goods.ToDictionary(kv => kv.Key, kv => new PlaygroundGood
        {
            Output = kv.Value.Output, InputUse = kv.Value.InputUse, Capacity = kv.Value.Capacity, Companies = kv.Value.Companies,
        });
        IndustryDefinition? Maker(string good) => settings.Industries.FirstOrDefault(i => i.Good == good);
        double? Capacity(string good, PlaygroundGood f) =>
            f.Capacity ?? (f.Companies is int n && Maker(good) is { } d ? n * Math.Max(0, d.CapacityPerCompany) : null);
        // Goods used per person, other than the shops' (set up from spending), and every input of its factories.
        foreach (var g in settings.Goods.Where(g => g.HouseholdUsePerPerson + g.BusinessUsePerPerson > 0
                                                    && settings.Industries.All(i => i.Good != g.Id || i.Zone != ZoneType.Commercial)))
            goods.TryAdd(g.Id, new PlaygroundGood());
        foreach (var (good, f) in goods.ToList())
            if (Capacity(good, f) > 0 && Maker(good) is { } d)
                foreach (var input in d.InputsPerUnit.Keys) goods.TryAdd(input, new PlaygroundGood());

        // Output starts at full capacity, then twice: what the workers can staff of it (it barely moves the second time).
        var output = goods.ToDictionary(kv => kv.Key, kv => kv.Value.Output ?? Capacity(kv.Key, kv.Value) ?? 0);
        CitySnapshot Build()
        {
            var built = new SyntheticCity(c.Id);
            foreach (var gate in gates) built.Gate(gate.EndpointKey, gate.TransportModes[0]);
            foreach (var (good, f) in goods.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                var definition = settings.Goods.FirstOrDefault(g => g.Id == good);
                var chain = goods.Keys.Sum(made => Maker(made)?.InputsPerUnit.TryGetValue(good, out var perUnit) == true ? output[made] * perUnit : 0);
                var use = f.InputUse ?? population * ((definition?.HouseholdUsePerPerson ?? 0) + (definition?.BusinessUsePerPerson ?? 0)) + chain;
                built.Resource(good, output[good], use, Capacity(good, f), f.Companies);
            }
            return Finish(built.Capture(), forcePeople: true);
        }
        for (var pass = 0; pass < 2; pass++)
        {
            var model = CityModel.FromSnapshot(Build(), settings);
            foreach (var (good, f) in goods.Where(kv => kv.Value.Output == null))
            {
                var industry = model.Industries.Values.FirstOrDefault(i => i.Good == good);
                output[good] = industry == null ? 0 : (Capacity(good, f) ?? 0) * GoodsDynamics.StaffedShare(model, settings, industry);
            }
        }
        return Build();

        CitySnapshot Finish(CitySnapshot snapshot, bool forcePeople = false)
        {
            AddPeople(snapshot, c, settings, forcePeople);
            if (c.Zoned != null) snapshot.ZonedLand = c.Zoned.Copy();
            return snapshot;
        }
    }

    /// <summary>
    /// A city's people and homes, when the map sets any of them (or always, with <paramref name="always"/>): the population is split across the groups like their
    /// default populations; homes and zoned land default as in PeopleDynamics.Attach. Without them the city reports no
    /// people and gets the groups' defaults when the region starts.
    /// </summary>
    public static void AddPeople(CitySnapshot snapshot, PlaygroundCity c, ModelParameters settings, bool always = false)
    {
        if (!always && c.Population == null && c.Homes == null && c.ZonedHomes == null) return;
        var groups = settings.PeopleGroups.OrderBy(g => g.Id, StringComparer.Ordinal).ToList();
        var defaults = groups.Sum(g => g.DefaultPopulation);
        var population = c.Population ?? defaults;
        snapshot.People = groups.Select(g => new GroupObservation
        {
            GroupId = g.Id,
            Population = defaults > 0 ? population * g.DefaultPopulation / defaults : population / Math.Max(1, groups.Count),
        }).ToList();
        snapshot.Housing = c.Homes ?? population * settings.People.InitialHousingRatio;
        snapshot.ZonedHomes = c.ZonedHomes ?? snapshot.Housing * settings.People.ZonedHousingRatio;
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
        {
            foreach (var good in c.Goods.Keys.Where(g => model.Settings.Goods.All(x => x.Id != g)))
                problems.Add($"cities[{c.Id}]: reports '{good}', which is not in the goods list");
            foreach (var (name, v) in new[] { ("population", c.Population), ("homes", c.Homes), ("zonedHomes", c.ZonedHomes),
                                              ("zoned.extraction", c.Zoned?.Extraction), ("zoned.industrial", c.Zoned?.Industrial),
                                              ("zoned.commercial", c.Zoned?.Commercial), ("zoned.office", c.Zoned?.Office) })
                if (v is double x && !(x >= 0 && double.IsFinite(x))) problems.Add($"cities[{c.Id}].{name} must be a number >= 0, got {x}");
        }
        return problems;
    }

    public const int MaxDays = 500;

    /// <summary>
    /// One play action on a world the browser holds (the server keeps nothing). "start" builds the world from the map;
    /// "load", "play", "save", "close", "switch" and "change" run a PlaySession on it. Synthetic results, not CS2.
    /// </summary>
    public static PlayResponse Play(PlayRequest request)
    {
        var response = new PlayResponse();
        try
        {
            PlaySession session;
            if (request.Action == "start")
            {
                if (request.Model == null) { response.Errors.Add("start needs the map"); return response; }
                response.Errors.AddRange(Problems(request.Model));
                if (response.Errors.Count > 0) return response;
                var scenario = ToScenario(request.Model);
                var world = new PlayWorld();
                session = PlaySession.Start(world.Mod, world.Game, scenario.Manifest, scenario.LatestSnapshots);
                response.World = world;
            }
            else
            {
                if (request.World == null) { response.Errors.Add("start first"); return response; }
                session = new PlaySession(request.World.Mod, request.World.Game);
                response.World = request.World;
                switch (request.Action)
                {
                    case "load": response.CatchUp = session.Load(request.City ?? "")?.Describe(session.Settings) ?? new(); break;
                    case "save": session.Save(); break;
                    case "close": session.Close(save: true); break;
                    case "switch": response.CatchUp = session.Switch(request.City ?? "")?.Describe(session.Settings) ?? new(); break;
                    case "change":
                        if (request.Change == null) throw new ArgumentException("no change given");
                        foreach (var pct in new[] { request.Change.WorldPricePercent, request.Change.CapacityPercent, request.Change.UsePercent,
                                                    request.Change.HomesPercent, request.Change.IndustryPercent, request.Change.ExtractionPercent,
                                                    request.Change.CommercialPercent, request.Change.OfficePercent })
                            if (!double.IsFinite(pct) || pct < -100 || pct > 1000) throw new ArgumentException("changes must be between -100% and +1000%");
                        if (!double.IsFinite(request.Change.HomesAdded) || request.Change.HomesAdded < 0 || request.Change.HomesAdded > 1e7)
                            throw new ArgumentException("homes zoned must be between 0 and 10,000,000 people");
                        session.Apply(request.Change);
                        break;
                    case "play":
                        if (request.Days < 1 || request.Days > MaxDays) throw new ArgumentException($"days must be 1 to {MaxDays}");
                        response.Days = session.Play(request.Days);
                        break;
                    default: throw new ArgumentException($"unknown action '{request.Action}'");
                }
            }
            response.Clock = session.Clock;
            foreach (var c in session.Storage.ReadRegion().Cities.Where(c => c.CityId != session.Clock.Loaded))
                response.Previews[c.CityId] = session.Preview(c.CityId)?.Describe(session.Settings) ?? new();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { response.Errors.Add(ex.Message); }
        catch (RegionStateException ex) { response.Errors.AddRange(ex.Problems); }
        return response;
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
            var traffic = engine.Traffic(state);
            var signals = SignalPlanner.Step(null, state, engine);
            double? Buy(string city, string good) => signals.Signals.FirstOrDefault(x => x.CityId == city && x.ResourceId == good)?.Buy.Target;
            double? Sell(string city, string good) => signals.Signals.FirstOrDefault(x => x.CityId == city && x.ResourceId == good)?.Sell.Target;
            foreach (var l in traffic.Links.Values) result.Links[l.LinkId] = l;
            foreach (var g in traffic.Gateways.Values) result.WorldConnections[g.CityId] = g;
            // Every city as the mod would estimate it on day 0, visiting each other (step 9e).
            var estimates = model.Cities.ToDictionary(c => c.Id, c => ModRuntime.Estimate(state.Snapshots.First(s => s.CityId == c.Id), model.Settings));
            var visitors = new SortedDictionary<string, double>(StringComparer.Ordinal);
            PeopleDynamics.Visits(estimates.Values.ToList(), state.Manifest, visitors);
            foreach (var kv in visitors) result.LinkVisitors[kv.Key] = kv.Value;
            foreach (var c in model.Cities)
            {
                var snapshot = state.Snapshots.First(s => s.CityId == c.Id);
                var goods = new Dictionary<string, GoodAnalysis>();
                foreach (var good in model.Settings.Goods)
                {
                    var analysis = new GoodAnalysis
                    {
                        Quote = engine.Quote(state, new QuoteRequest { DestCityId = c.Id, ResourceId = good.Id }),
                        Sources = traffic.SourcesOf(c.Id, good.Id),
                    };
                    var obs = snapshot.Resources.FirstOrDefault(r => r.ResourceId == good.Id);
                    if (obs != null)
                    {
                        analysis.Output = obs.RealizedOutputPerGameDay; analysis.Use = obs.InputUsePerGameDay;
                        analysis.Capacity = obs.CapacityEstimatePerGameDay; analysis.Companies = obs.ProducerCompanyCount;
                        analysis.Demand = DemandRule.Deficit(obs) ?? 0;
                        var supply = SupplyRule.Evaluate(obs);
                        analysis.EffectiveOffer = supply.EffectiveOfferPerGameDay;
                        analysis.SupplyExcluded = supply.ExcludedReason;
                        analysis.SupplyNote = supply.Note;
                    }
                    goods[good.Id] = analysis;
                }
                // What each industry here pays for its inputs per unit made, input by input.
                var cityModel = CityModel.FromSnapshot(snapshot, model.Settings);
                result.Estimates[c.Id] = Estimate(estimates[c.Id], model.Settings, (g) => traffic.SalesOf(c.Id, g));
                foreach (var ind in cityModel.Industries.Values.Where(i => i.Capacity > 0 && goods.ContainsKey(i.Good)))
                    goods[ind.Good].Production.Add(new ProductionCost
                    {
                        IndustryId = ind.IndustryId,
                        IndustryName = model.Settings.Industries.FirstOrDefault(i => i.Id == ind.IndustryId)?.Name ?? ind.IndustryId,
                        Output = ind.Output,
                        SellsFor = Sell(c.Id, ind.Good),
                        Inputs = GoodsDynamics.InputCosts(cityModel, model.Settings, ind.IndustryId, g => Buy(c.Id, g), g => Sell(c.Id, g)),
                    });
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
            result.Estimates.Clear();
            result.LinkVisitors.Clear();
            result.Markets.Clear();
            result.Links.Clear();
            result.WorldConnections.Clear();
        }
        return result;
    }

    /// <summary>A city as the mod would estimate it on day 0, with its demand per zone (an estimate).</summary>
    public static CityEstimate Estimate(CitySnapshot snapshot, ModelParameters settings, Func<string, double>? regionalSales = null) =>
        Estimate(ModRuntime.Estimate(snapshot, settings), settings, regionalSales);

    /// <summary>The same, for a city already estimated (with its visitors, step 9e).</summary>
    public static CityEstimate Estimate(CityModel city, ModelParameters settings, Func<string, double>? regionalSales = null)
    {
        var visits = city.VisitFigures();
        var estimate = new CityEstimate
        {
            Population = city.TotalPopulation(), Homes = city.Housing, ZonedHomes = city.ZonedHomes,
            Demand = PeopleDynamics.Demand(city, settings, regionalSales),
            ShopJobs = city.People.Values.Sum(g => g.ShopJobs), ServiceJobs = city.People.Values.Sum(g => g.ServiceJobs),
            Unemployment = city.UnemploymentRate() * 100,
            VisitorsIn = city.Visits.VisitorsIn, TouristsIn = city.Visits.TouristsIn, VisitorsOut = city.Visits.DayTripsOut + city.Visits.OvernightStaysOut,
            VisitorSpending = visits.SpendingIn ?? 0, SpendingAway = visits.SpendingAway ?? 0,
        };
        foreach (ZoneType z in Enum.GetValues(typeof(ZoneType)))
        {
            estimate.Zoned.Set(z, city.ZonedLand(z, settings));
            estimate.Built.Set(z, city.BuiltLand(z, settings));
        }
        return estimate;
    }

    /// <summary>Converts a built-in scenario into an editable sandbox. Cities are laid out on a circle.</summary>
    public static PlaygroundModel FromScenario(RegionScenario scenario)
    {
        var m = scenario.Manifest;
        var settings = Clone(m.Parameters);
        // Examples without scarcity or congestion open with the sandbox defaults switched on, so supply, demand and busy
        // roads matter.
        settings.Scarcity ??= DefaultSettings().Scarcity;
        settings.Congestion ??= DefaultSettings().Congestion;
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
                WorldCapacityPerDay = m.WorldGateways.FirstOrDefault(g => g.CityId == c.CityId)?.CapacityPerDay,
            };
            if (latest.TryGetValue(c.CityId, out var snapshot) && snapshot.People.Count > 0)
            {
                // Its people (the sandbox splits them over the groups like their default populations again).
                city.Population = snapshot.People.Sum(g => g.Population ?? 0);
                city.Homes = snapshot.Housing;
                city.ZonedHomes = snapshot.ZonedHomes;
            }
            city.Zoned = snapshot?.ZonedLand?.Copy();
            if (snapshot != null)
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
                OneWay = !l.Bidirectional, Broken = l.Broken, CapacityPerDay = l.CapacityPerDay,
            });
        return model;
    }

    /// <summary>A deep copy, so editing the sandbox never changes a built-in scenario.</summary>
    private static ModelParameters Clone(ModelParameters p) =>
        System.Text.Json.JsonSerializer.Deserialize<ModelParameters>(System.Text.Json.JsonSerializer.Serialize(p))!;
}

/// <summary>Everything a play session keeps: the mod's region data and the stand-in game's saves.</summary>
public sealed class PlayWorld
{
    public MemoryRegionStorage Mod { get; set; } = new();
    public GameSaves Game { get; set; } = new();
}

public sealed class PlayRequest
{
    /// <summary>start, load, play, save, close, switch or change.</summary>
    public string Action { get; set; } = "";
    /// <summary>The map, for start.</summary>
    public PlaygroundModel? Model { get; set; }
    /// <summary>The world returned by the previous action.</summary>
    public PlayWorld? World { get; set; }
    public string? City { get; set; }
    public int Days { get; set; }
    public RegionChange? Change { get; set; }
}

public sealed class PlayResponse
{
    public List<string> Errors { get; set; } = new();
    public PlayWorld? World { get; set; }
    public RegionClock? Clock { get; set; }
    /// <summary>The days just played (play only).</summary>
    public List<DayRecord> Days { get; set; } = new();
    /// <summary>What the city just loaded catches up on, in words (load and switch).</summary>
    public List<string> CatchUp { get; set; } = new();
    /// <summary>What each closed city would catch up on if it were loaded now, in words.</summary>
    public Dictionary<string, List<string>> Previews { get; set; } = new();
}
