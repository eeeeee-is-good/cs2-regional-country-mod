using System.Text.Json;
using Regions.Contracts;
using Regions.Store;

namespace Regions.Playground;

/// <summary>One city the mod has read in the game (its files under ModsData/Regions/_readings).</summary>
public sealed class GameCityInfo
{
    public string Id { get; set; } = "";
    /// <summary>The city's name in the game: what a region file lists as its SaveRef.</summary>
    public string Name { get; set; } = "";
    public double? Population { get; set; }
    public double? GameDays { get; set; }
    public int Goods { get; set; }
    public List<GameConnection> Connections { get; set; } = new();
    public DateTime WrittenUtc { get; set; }
}

/// <summary>A region folder under ModsData/Regions.</summary>
public sealed class GameRegionInfo
{
    public string Id { get; set; } = "";
    public List<string> Cities { get; set; } = new();
}

/// <summary>
/// The sandbox's side of connecting real cities (plan step 12): it reads what the mod wrote in the game and writes the
/// region file the mod reads. Everything is under the game's user data folder, ModsData/Regions (V-04): the mod's
/// readings in _readings, one folder per region (RegionStore layout). Saves are never read or written. The user data
/// folder is %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II, or REGIONS_USERDATA when set.
/// </summary>
public static class GameBridge
{
    public static string UserData => Environment.GetEnvironmentVariable("REGIONS_USERDATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II");
    public static string Root => Path.Combine(UserData, "ModsData", "Regions");
    public static string Readings => Path.Combine(Root, "_readings");

    /// <summary>The resources CS2 grows or extracts (farms, forestry, mines, oil, fishing): an estimate of which goods
    /// come from extractors, used only to give imported industries a zone.</summary>
    private static readonly HashSet<string> Extracted = new(StringComparer.Ordinal)
        { "Grain", "Livestock", "Cotton", "Vegetables", "Wood", "Oil", "Ore", "Coal", "Stone", "Fish" };

    private static readonly JsonSerializerOptions ReadingJson = new() { PropertyNameCaseInsensitive = true };

    // The mod's reading file (CS2Integration CityReading), only the parts used here.
    private sealed class Reading
    {
        public string CityName { get; set; } = "";
        public int Population { get; set; }
        public int[] Education { get; set; } = new int[5];
        public bool HouseholdsCounted { get; set; }
        public List<ReadingGood> Goods { get; set; } = new();
        public List<ReadingConnection> Connections { get; set; } = new();
    }
    private sealed class ReadingGood
    {
        public string Resource { get; set; } = "";
        public int Produced { get; set; }
        public int ProducerCompanies { get; set; }
        public int ProductionWithCurrentWorkers { get; set; }
        public int CurrentWorkers { get; set; }
        public int ShopCompanies { get; set; }
        public float Price { get; set; }
        public float Weight { get; set; }
        public bool Tradable { get; set; }
        /// <summary>A leisure good (meals, lodging, entertainment, recreation): bought where it is, never shipped.</summary>
        public bool Leisure { get; set; }
        /// <summary>Taken from a reading with prices (not a placeholder).</summary>
        [System.Text.Json.Serialization.JsonIgnore] public bool Described { get; set; }
    }
    private sealed class ReadingConnection
    {
        public string Key { get; set; } = "";
        public List<TransportMode> Modes { get; set; } = new();
        public bool Goods { get; set; }
    }

    private static (CitySnapshot Snapshot, Reading? Reading)? Load(string id)
    {
        var snapshotPath = Path.Combine(Readings, id + ".snapshot.json");
        if (!File.Exists(snapshotPath)) return null;
        var snapshot = RegionJson.FromBytes<CitySnapshot>(File.ReadAllBytes(snapshotPath));
        var readingPath = Path.Combine(Readings, id + ".reading.json");
        Reading? reading = null;
        if (File.Exists(readingPath))
        {
            var options = new JsonSerializerOptions(ReadingJson);
            options.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            reading = JsonSerializer.Deserialize<Reading>(File.ReadAllBytes(readingPath), options);
        }
        return (snapshot, reading);
    }

    /// <summary>Every city the mod has read, newest first.</summary>
    public static List<GameCityInfo> Cities()
    {
        var list = new List<GameCityInfo>();
        if (!Directory.Exists(Readings)) return list;
        foreach (var file in Directory.GetFiles(Readings, "*.snapshot.json"))
        {
            var id = Path.GetFileName(file)[..^".snapshot.json".Length];
            try
            {
                var loaded = Load(id);
                if (loaded == null) continue;
                var (s, r) = loaded.Value;
                list.Add(new GameCityInfo
                {
                    Id = id, Name = r?.CityName ?? id, GameDays = s.GameDays, Goods = s.Resources.Count,
                    Population = r != null ? r.Population : s.People.Count > 0 ? s.People.Sum(p => p.Population ?? 0) : null,
                    Connections = s.OutsideConnections.Select(c => new GameConnection { Key = c.EndpointKey, Modes = c.TransportModes.ToList() }).ToList(),
                    WrittenUtc = File.GetLastWriteTimeUtc(file),
                });
            }
            catch (Exception) { /* a damaged file is left out of the list */ }
        }
        return list.OrderByDescending(c => c.WrittenUtc).ToList();
    }

    public static List<GameRegionInfo> Regions()
    {
        var list = new List<GameRegionInfo>();
        if (!Directory.Exists(Root)) return list;
        foreach (var dir in Directory.GetDirectories(Root).OrderBy(d => d, StringComparer.Ordinal))
        {
            if (Path.GetFileName(dir).StartsWith('_') || !File.Exists(Path.Combine(dir, "region.json"))) continue;
            try
            {
                var m = RegionFolder.Open(dir).ReadRegion();
                list.Add(new GameRegionInfo { Id = Path.GetFileName(dir), Cities = m.Cities.Select(c => c.DisplayName).ToList() });
            }
            catch (Exception) { list.Add(new GameRegionInfo { Id = Path.GetFileName(dir), Cities = new() { "(region.json could not be read)" } }); }
        }
        return list;
    }

    /// <summary>
    /// A new sandbox map of the chosen game cities with their real figures (typed: they are the game's, not worked out)
    /// and their connections, laid out on a circle, no links yet. The settings describe the game's goods: each good the
    /// cities report, at the game's fixed price (V-10; the world pays it too, V-40), weightless office goods (V-41) and
    /// local shop goods; people groups are the game's five education levels. Industries are ESTIMATES from the readings
    /// (capacity per company, workers per unit), for the simulator only.
    /// </summary>
    public static PlaygroundModel NewRegion(IReadOnlyList<string> ids)
    {
        var loaded = ids.Select(id => (Id: id, Data: Load(id) ?? throw new ArgumentException($"no reading for '{id}'"))).ToList();
        var settings = Playground.DefaultSettings();
        settings.Visits = null;
        string[] levels = { "uneducated", "poorlyEducated", "educated", "wellEducated", "highlyEducated" };
        string[] levelNames = { "Uneducated", "Poorly educated", "Educated", "Well educated", "Highly educated" };
        settings.PeopleGroups = levels.Select((id, i) => new PeopleGroup { Id = id, Name = levelNames[i], DefaultPopulation = 1000 }).ToList();

        var goods = new SortedDictionary<string, ReadingGood>(StringComparer.Ordinal);
        var perCompany = new Dictionary<string, (double Capacity, double Companies, double Workers, double Production)>(StringComparer.Ordinal);
        var people = new double[5];
        foreach (var (_, (s, r)) in loaded)
        {
            foreach (var res in s.Resources) if (!goods.ContainsKey(res.ResourceId)) goods[res.ResourceId] = new ReadingGood { Resource = res.ResourceId, Price = 0, Tradable = true };
            if (r == null) continue;
            // Only a reading with the game's prices (mod 0.3 and later) describes the goods (flags included, even for a good
            // whose price is 0, such as Lodging); an older one leaves them tradable at the default price.
            var priced = r.Goods.Any(g => g.Price > 0);
            foreach (var g in r.Goods)
            {
                if (priced && goods.TryGetValue(g.Resource, out var known) && !known.Described) { g.Described = true; goods[g.Resource] = g; }
                var t = perCompany.TryGetValue(g.Resource, out var x) ? x : default;
                perCompany[g.Resource] = (t.Capacity + g.ProductionWithCurrentWorkers, t.Companies + g.ProducerCompanies, t.Workers + g.CurrentWorkers, t.Production + g.Produced);
            }
            if (r.HouseholdsCounted) for (var i = 0; i < 5; i++) people[i] += r.Education[i];
        }
        var shares = people.Sum() > 0 ? people.Select(p => p / people.Sum()).ToArray() : Enumerable.Repeat(0.2, 5).ToArray();

        settings.Goods = goods.Values.Select(g =>
        {
            // No price read (an older reading): the default region's price for it, else 100.
            var price = g.Price > 0 ? g.Price : RegionDefaults.Parameters().Goods.FirstOrDefault(d => d.Id == g.Resource)?.ProducerPrice ?? 100;
            var weightless = g.Weight == 0 && g.Price > 0;
            return new GoodDefinition
            {
                Id = g.Resource, Name = g.Resource, ProducerPrice = price, WorldPrice = price, ExportPrice = price,
                Modes = weightless || !g.Tradable || g.Leisure ? new List<TransportMode>() : new List<TransportMode> { TransportMode.Road, TransportMode.Rail, TransportMode.Ship },
                // Shop and leisure goods are sold where they are made (round B on 2026-12-06 showed Lodging, flagged
                // tradable by the game, offered from a neighbour).
                Weightless = weightless && g.Tradable && !g.Leisure, Local = !g.Tradable || g.Leisure, PriceSensitivity = 0.5,
            };
        }).ToList();
        settings.Industries = goods.Keys.Where(id => perCompany.TryGetValue(id, out var t) && t.Companies > 0).Select(id =>
        {
            var t = perCompany[id];
            var g = settings.Goods.First(x => x.Id == id);
            var jobsPerUnit = t.Production > 0 ? t.Workers / t.Production : 0;
            return new IndustryDefinition
            {
                Id = id.ToLowerInvariant() + "-makers", Name = id + " makers (estimate)", Good = id,
                CapacityPerCompany = Math.Max(1, t.Capacity / t.Companies),
                JobsPerUnit = levels.Select((l, i) => (l, i)).ToDictionary(x => x.l, x => jobsPerUnit * shares[x.i]),
                Zone = g.Weightless ? ZoneType.Office : g.Local ? ZoneType.Commercial : Extracted.Contains(id) ? ZoneType.Extraction : ZoneType.Industrial,
            };
        }).ToList();

        var model = new PlaygroundModel { Settings = settings };
        for (var i = 0; i < loaded.Count; i++)
        {
            var (id, (s, r)) = loaded[i];
            var angle = Math.PI + 2 * Math.PI * i / Math.Max(1, loaded.Count);
            model.Cities.Add(new PlaygroundCity
            {
                Id = id, Name = r?.CityName ?? id,
                X = Math.Round(500 + 250 * Math.Cos(angle)), Y = Math.Round(350 + 220 * Math.Sin(angle)),
                Population = r != null ? r.Population : s.People.Count > 0 ? s.People.Sum(p => p.Population ?? 0) : null,
                Goods = s.Resources.ToDictionary(x => x.ResourceId, x => new PlaygroundGood
                {
                    Output = x.RealizedOutputPerGameDay, InputUse = x.InputUsePerGameDay, Capacity = x.CapacityEstimatePerGameDay, Companies = x.ProducerCompanyCount,
                }),
                Game = new PlaygroundGameCity
                {
                    SaveRef = r?.CityName ?? id,
                    Connections = s.OutsideConnections.Select(c => new GameConnection { Key = c.EndpointKey, Modes = c.TransportModes.ToList() }).ToList(),
                },
            });
        }
        return model;
    }

    /// <summary>An existing region opened in the sandbox: its cities as read in the game now, placed and linked as the
    /// region file says, with its settings.</summary>
    public static PlaygroundModel OpenRegion(string regionId)
    {
        var folder = Path.Combine(Root, regionId);
        if (regionId.StartsWith('_') || !File.Exists(Path.Combine(folder, "region.json"))) throw new ArgumentException($"no region '{regionId}'");
        var manifest = RegionFolder.Open(folder).ReadRegion();
        var model = NewRegion(manifest.Cities.Select(c => c.CityId).ToList());
        model.Settings = manifest.Parameters;
        foreach (var c in model.Cities)
        {
            var entry = manifest.Cities.First(e => e.CityId == c.Id);
            c.Name = entry.DisplayName;
            if (entry.Placement != null) { c.X = Math.Round(entry.Placement.OriginXMetres / 1000); c.Y = Math.Round(entry.Placement.OriginYMetres / 1000); }
            var gate = manifest.WorldGateways.FirstOrDefault(g => g.CityId == c.Id);
            if (gate != null) { c.WorldGatewayKm = gate.DistanceKm; c.WorldCapacityPerDay = gate.CapacityPerDay; c.Game!.WorldEndpoint = gate.EndpointKey; }
        }
        model.Links = manifest.Links.Select(l => new PlaygroundLink
        {
            Id = l.LinkId, A = l.A.CityId, B = l.B.CityId, Mode = l.Mode, DistanceKm = l.DistanceKm, AutoDistance = false,
            OneWay = !l.Bidirectional, Broken = l.Broken, CapacityPerDay = l.CapacityPerDay, EndpointA = l.A.EndpointKey, EndpointB = l.B.EndpointKey,
        }).ToList();
        return model;
    }

    /// <summary>
    /// Writes the region the mod reads: ModsData/Regions/&lt;regionId&gt;/region.json, made from the map (cities, links with
    /// the game's connection keys, world connections, settings), and each game city's latest figures into cities/ (only
    /// when newer, as the region folder always does). Only game cities are allowed: a made-up city has no save to load.
    /// Returns the folder and the problems (nothing is written when there are any).
    /// </summary>
    public static (string Folder, List<string> Problems) SaveRegion(string regionId, PlaygroundModel model)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(regionId) || regionId.StartsWith('_') || regionId.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')))
            problems.Add("the region's id must be letters, digits, - and _ (not starting with _)");
        problems.AddRange(Playground.Problems(model));
        foreach (var c in model.Cities.Where(c => c.Game == null)) problems.Add($"{c.Name}: not a game city (add cities with \"Game cities\")");
        foreach (var g in model.Cities.Where(c => c.Game != null).GroupBy(c => c.Game!.SaveRef).Where(g => g.Count() > 1))
            problems.Add($"two cities are called '{g.Key}' in the game; the mod tells cities apart by name");
        var folder = Path.Combine(Root, regionId);
        if (problems.Count > 0) return (folder, problems);

        string? Endpoint(PlaygroundCity c, TransportMode mode, string? chosen, string what)
        {
            var options = c.Game!.Connections.Where(x => x.Modes.Contains(mode)).Select(x => x.Key).ToList();
            if (chosen != null && options.Contains(chosen)) return chosen;
            if (options.Count > 0) return options[0];
            problems.Add($"{what}: {c.Name} has no {mode} connection in the game");
            return null;
        }
        var byId = model.Cities.ToDictionary(c => c.Id);
        var manifest = new RegionManifest { RegionId = regionId, Parameters = model.Settings };
        foreach (var c in model.Cities)
            manifest.Cities.Add(new CityEntry
            {
                CityId = c.Id, DisplayName = c.Name, SaveRef = c.Game!.SaveRef,
                Placement = new Placement { OriginXMetres = c.X * 1000, OriginYMetres = c.Y * 1000, SizeXMetres = 14336, SizeYMetres = 14336 },
            });
        foreach (var l in model.Links)
        {
            var a = byId[l.A]; var b = byId[l.B];
            var ka = Endpoint(a, l.Mode, l.EndpointA, $"link {a.Name}-{b.Name}");
            var kb = Endpoint(b, l.Mode, l.EndpointB, $"link {a.Name}-{b.Name}");
            if (ka == null || kb == null) continue;
            manifest.Links.Add(new LinkEntry
            {
                LinkId = l.Id, A = new EndpointRef { CityId = a.Id, EndpointKey = ka }, B = new EndpointRef { CityId = b.Id, EndpointKey = kb },
                Mode = l.Mode, DistanceKm = l.DistanceKm, Bidirectional = !l.OneWay, Broken = l.Broken, CapacityPerDay = l.CapacityPerDay,
            });
        }
        foreach (var c in model.Cities.Where(c => c.WorldGatewayKm != null))
        {
            var key = Endpoint(c, TransportMode.Road, c.Game!.WorldEndpoint, $"world connection of {c.Name}");
            if (key != null)
                manifest.WorldGateways.Add(new WorldGateway { CityId = c.Id, EndpointKey = key, Mode = TransportMode.Road, DistanceKm = c.WorldGatewayKm!.Value, CapacityPerDay = c.WorldCapacityPerDay });
        }
        if (problems.Count > 0) return (folder, problems);

        var region = File.Exists(Path.Combine(folder, "region.json")) ? RegionFolder.Open(folder) : RegionFolder.Create(folder, manifest);
        region.WriteRegion(manifest);
        foreach (var c in model.Cities)
        {
            var loaded = Load(c.Id);
            if (loaded == null) continue;
            var snapshot = loaded.Value.Snapshot;
            var existing = region.ReadCities().FirstOrDefault(x => x.CityId == c.Id);
            if (existing != null && existing.Seq >= snapshot.Seq) continue;   // the region already has newer figures
            region.WriteCity(snapshot);
        }
        return (folder, problems);
    }
}
