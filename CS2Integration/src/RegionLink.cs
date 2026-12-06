using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Colossal.PSI.Environment;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Regions.Contracts;
using Regions.Engine;

namespace Regions.CS2Integration
{
    /// <summary>The loaded city's place in a region: the region file and the city's id in it.</summary>
    internal sealed class RegionMembership
    {
        public string Folder = "";
        public RegionManifest Manifest = new RegionManifest();
        public CityEntry City = new CityEntry();
        public string CityId => City.CityId;
    }

    /// <summary>What the region means for the loaded city now: its neighbours and, per good, where it would come from.
    /// Modelled prices, never applied to the game (step 12 changes nothing).</summary>
    internal sealed class RegionView
    {
        public string RegionId = "";
        public string CityId = "";
        public string CityName = "";
        public double GameDays;
        public List<NeighbourView> Neighbours = new List<NeighbourView>();
        public List<GoodView> Goods = new List<GoodView>();
        /// <summary>Why the region could not be worked out (missing or invalid files), in words; empty when it was.</summary>
        public List<string> Problems = new List<string>();
    }

    internal sealed class NeighbourView
    {
        public string CityId = "";
        public string Name = "";
        public double? Population;
        public int Seq;
        public double? GameDays;
        /// <summary>Direct links to the loaded city: mode and km.</summary>
        public List<string> Links = new List<string>();
    }

    internal sealed class GoodView
    {
        public string Good = "";
        public double? Use;
        public double? Output;
        /// <summary>Where the region says it would come from: a city's name, or "world via &lt;city&gt;".</summary>
        public string? BestFrom;
        public double? BestPrice;
        /// <summary>The cheapest way to bring it from the world (through this city's or another city's port).</summary>
        public double? WorldPrice;
        /// <summary>The region's cities that have it to spare (by name).</summary>
        public List<string> Sellers = new List<string>();
    }

    /// <summary>
    /// The region folders under ModsData/Regions (V-04): one folder per region, laid out as RegionStore/README.md says
    /// (region.json, cities/&lt;cityId&gt;.json). Folders whose name starts with "_" are the mod's own (readings, spikes).
    /// The sandbox writes region.json; the mod only reads it, finds the loaded city in it (its SaveRef is the city's name
    /// in the game), publishes the city's figures to cities/&lt;cityId&gt;.json (seq + 1, the newer one always wins) and reads
    /// the other cities' latest figures. It never writes region.json and never touches a save.
    /// </summary>
    internal static class RegionLink
    {
        public static string Root => Path.Combine(EnvPath.kUserDataPath, "ModsData", "Regions");

        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            Converters = new List<JsonConverter> { new StringEnumConverter() },
            NullValueHandling = NullValueHandling.Include,
            Formatting = Formatting.Indented,
        };

        /// <summary>The region the city belongs to: the first, by region id, whose file lists a city with this name as its
        /// SaveRef. null when none does (the city is not in a region yet).</summary>
        public static RegionMembership? Find(string cityName, Action<string> warn)
        {
            if (!Directory.Exists(Root) || string.IsNullOrWhiteSpace(cityName)) return null;
            var found = new List<RegionMembership>();
            foreach (var dir in Directory.GetDirectories(Root).OrderBy(d => d, StringComparer.Ordinal))
            {
                if (Path.GetFileName(dir).StartsWith("_", StringComparison.Ordinal)) continue;
                var file = Path.Combine(dir, "region.json");
                if (!File.Exists(file)) continue;
                RegionManifest? manifest;
                try { manifest = JsonConvert.DeserializeObject<RegionManifest>(File.ReadAllText(file), Json); }
                catch (Exception ex) { warn($"{file} could not be read ({ex.GetType().Name}: {ex.Message}); skipped"); continue; }
                var city = manifest?.Cities.FirstOrDefault(c => string.Equals((c.SaveRef ?? "").Trim(), cityName.Trim(), StringComparison.Ordinal));
                if (manifest != null && city != null) found.Add(new RegionMembership { Folder = dir, Manifest = manifest, City = city });
            }
            if (found.Count > 1)
                warn($"'{cityName}' is in {found.Count} regions ({string.Join(", ", found.Select(f => f.Manifest.RegionId))}); using {found[0].Manifest.RegionId}");
            return found.FirstOrDefault();
        }

        /// <summary>Publishes the city's figures under its id in the region: seq one above the region's copy.</summary>
        public static (string Path, int Seq) Publish(RegionMembership m, CitySnapshot snapshot)
        {
            var dir = Path.Combine(m.Folder, "cities");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, m.CityId + ".json");
            var previous = TryRead(path)?.Seq ?? 0;
            var copy = JsonConvert.DeserializeObject<CitySnapshot>(JsonConvert.SerializeObject(snapshot, Json), Json)!;
            copy.CityId = m.CityId;
            copy.Seq = previous + 1;
            WriteAtomic(path, ReadingWriter.Bytes(copy));
            return (path, copy.Seq);
        }

        /// <summary>The other cities' latest figures in the region (unreadable ones are reported and left out).</summary>
        public static List<CitySnapshot> Others(RegionMembership m, List<string> problems)
        {
            var list = new List<CitySnapshot>();
            foreach (var c in m.Manifest.Cities.Where(c => c.CityId != m.CityId).OrderBy(c => c.CityId, StringComparer.Ordinal))
            {
                var path = Path.Combine(m.Folder, "cities", c.CityId + ".json");
                if (!File.Exists(path)) { problems.Add($"{c.DisplayName}: no figures yet (load and save it once)"); continue; }
                var s = TryRead(path);
                if (s == null) { problems.Add($"{c.DisplayName}: its figures could not be read"); continue; }
                if (s.CityId != c.CityId) { problems.Add($"{c.DisplayName}: its file holds '{s.CityId}'"); continue; }
                list.Add(s);
            }
            return list;
        }

        /// <summary>
        /// Works out the region for the loaded city with the real engine (LandedCostEngine): its neighbours and, for each
        /// good it uses or makes, the cheapest offer and the cheapest world offer. Information only.
        /// </summary>
        public static RegionView View(RegionMembership m, CitySnapshot live, string cityName)
        {
            var view = new RegionView { RegionId = m.Manifest.RegionId, CityId = m.CityId, CityName = cityName, GameDays = live.GameDays ?? 0 };
            var others = Others(m, view.Problems);
            var self = JsonConvert.DeserializeObject<CitySnapshot>(JsonConvert.SerializeObject(live, Json), Json)!;
            self.CityId = m.CityId;
            string Name(string? id) => m.Manifest.Cities.FirstOrDefault(c => c.CityId == id)?.DisplayName ?? id ?? "";

            foreach (var o in others)
                view.Neighbours.Add(new NeighbourView
                {
                    CityId = o.CityId, Name = Name(o.CityId), Seq = o.Seq, GameDays = o.GameDays,
                    Population = o.People.Count > 0 ? o.People.Sum(p => p.Population ?? 0) : (double?)null,
                    Links = m.Manifest.Links.Where(l => (l.A.CityId == m.CityId && l.B.CityId == o.CityId) || (l.B.CityId == m.CityId && l.A.CityId == o.CityId))
                        .OrderBy(l => l.LinkId, StringComparer.Ordinal)
                        .Select(l => $"{l.Mode} {l.DistanceKm:0} km{(l.Broken ? " (broken)" : "")}").ToList(),
                });

            RegionState state;
            try { state = new RegionState(m.Manifest, others.Concat(new[] { self }).ToList()); }
            catch (Exception ex) { view.Problems.Add($"the region could not be set up: {ex.Message}"); return view; }
            var engine = new LandedCostEngine();
            var goods = new HashSet<string>(m.Manifest.Parameters.Goods.Select(g => g.Id), StringComparer.Ordinal);
            foreach (var r in self.Resources.Where(r => goods.Contains(r.ResourceId)).OrderBy(r => r.ResourceId, StringComparer.Ordinal))
            {
                var g = new GoodView { Good = r.ResourceId, Use = r.InputUsePerGameDay, Output = r.RealizedOutputPerGameDay };
                try
                {
                    var q = engine.Quote(state, new QuoteRequest { DestCityId = m.CityId, ResourceId = r.ResourceId });
                    if (q.SelectedOfferIndex is int i && i >= 0 && i < q.Offers.Count)
                    {
                        var best = q.Offers[i];
                        g.BestPrice = best.LandedPrice;
                        g.BestFrom = best.OriginKind == OriginKind.World ? $"world via {Name(best.WorldGatewayCityId)}" : Name(best.OriginCityId);
                    }
                    g.WorldPrice = q.Offers.Where(o => o.Eligible && o.OriginKind == OriginKind.World && o.LandedPrice != null).Select(o => o.LandedPrice).Min();
                    g.Sellers = q.Offers.Where(o => o.Eligible && o.OriginKind == OriginKind.City && o.OriginCityId != m.CityId)
                        .Select(o => Name(o.OriginCityId)).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
                }
                catch (Exception ex) { view.Problems.Add($"{r.ResourceId}: {ex.Message}"); }
                view.Goods.Add(g);
            }
            return view;
        }

        public static void WriteView(RegionMembership m, RegionView view)
        {
            var dir = Path.Combine(m.Folder, "views");
            Directory.CreateDirectory(dir);
            WriteAtomic(Path.Combine(dir, m.CityId + ".json"), ReadingWriter.Bytes(view));
        }

        private static CitySnapshot? TryRead(string path)
        {
            try { return File.Exists(path) ? JsonConvert.DeserializeObject<CitySnapshot>(File.ReadAllText(path), Json) : null; }
            catch (Exception) { return null; }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }
}
