using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Colossal.PSI.Environment;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Regions.Contracts;

namespace Regions.CS2Integration
{
    /// <summary>
    /// Plan step 11: writes what the mod read, in the mod's own folder only (never a save, never another mod's data):
    ///   ModsData/Regions/_readings/&lt;city&gt;.snapshot.json   the city's figures as a CitySnapshot (Contracts), seq + 1 each time
    ///   ModsData/Regions/_readings/&lt;city&gt;.reading.json    everything read, for checking against the game and calibrating
    /// No region yet (step 12), so the city's id is its name made safe for a file name. Files follow Contracts/README.md
    /// rules: camelCase, enums as names, explicit nulls, LF, UTF-8 without BOM; written to a .tmp file and moved over.
    /// V-04: EnvPath.kUserDataPath (Colossal.PSI.Common). V-03: the game's Newtonsoft.Json 13.0.2 (not shipped with the mod).
    /// </summary>
    internal static class ReadingWriter
    {
        public static string Folder => Path.Combine(EnvPath.kUserDataPath, "ModsData", "Regions", "_readings");

        private static readonly JsonSerializerSettings Json = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            Converters = new List<JsonConverter> { new StringEnumConverter() },
            NullValueHandling = NullValueHandling.Include,
            Formatting = Formatting.Indented,
        };

        public static string CityId(string cityName)
        {
            var sb = new StringBuilder();
            foreach (var ch in (cityName ?? "").Trim().ToLowerInvariant())
                sb.Append(char.IsLetterOrDigit(ch) && ch < 128 ? ch : '-');
            var id = sb.ToString().Trim('-');
            while (id.Contains("--")) id = id.Replace("--", "-");
            return id.Length == 0 ? "city" : id;
        }

        /// <summary>The city's figures as the region will read them. Unknown stays null, never zero.</summary>
        public static CitySnapshot ToSnapshot(CityReading r, int seq)
        {
            string[] levels = { "uneducated", "poorlyEducated", "educated", "wellEducated", "highlyEducated" };
            return new CitySnapshot
            {
                CityId = CityId(r.CityName),
                Seq = seq,
                GameDays = Math.Round(r.GameDays, 4),
                Resources = r.Goods.Where(g => g.Produced != 0 || g.UsedTotal != 0 || g.ProducerCompanies != 0)
                    .Select(g => new ResourceObservation
                    {
                        ResourceId = g.Resource,
                        RealizedOutputPerGameDay = g.Produced,
                        InputUsePerGameDay = g.UsedTotal,
                        // What its companies can make with the workers they have now; unknown when it has none.
                        CapacityEstimatePerGameDay = g.ProducerCompanies > 0 ? g.ProductionWithCurrentWorkers : (double?)null,
                        ProducerCompanyCount = g.ProducerCompanies,
                    }).OrderBy(x => x.ResourceId, StringComparer.Ordinal).ToList(),
                // By the game's five education levels, all ages; mapping them to the region's groups is step 12's.
                // Not counted yet (just after a load): not reported, never zeros.
                People = !r.HouseholdsCounted ? new List<GroupObservation>()
                    : levels.Select((id, i) => new GroupObservation { GroupId = id, Population = r.Education[i] })
                        .OrderBy(g => g.GroupId, StringComparer.Ordinal).ToList(),
                // The game counts homes in households, not people: left unknown here (households are in the reading).
                Housing = null,
                ZonedHomes = null,
                ZonedLand = null,
                // The game's own bars (V-38), read only: residential is the highest of its three densities.
                Demand = new ZoneDemand
                {
                    Residential = Math.Max(r.ResidentialBuildingDemand[0], Math.Max(r.ResidentialBuildingDemand[1], r.ResidentialBuildingDemand[2])),
                    Commercial = r.CommercialBuildingDemand,
                    Industrial = Math.Max(r.IndustrialBuildingDemand, r.StorageBuildingDemand),
                    Office = r.OfficeBuildingDemand,
                },
                Visits = new VisitFigures { TouristsIn = r.CurrentTourists },
                // Its transport outside connections (V-06, V-08): the region's links name them by key.
                OutsideConnections = r.Connections.Select(c => new OutsideConnectionInfo
                {
                    EndpointKey = c.Key, Kind = ConnectionKind.Transport, TransportModes = c.Modes.ToList(),
                }).OrderBy(c => c.EndpointKey, StringComparer.Ordinal).ToList(),
            };
        }

        /// <summary>Writes both files for the city; returns the snapshot's path, seq and SHA-256.</summary>
        public static (string Path, int Seq, string Sha256) Write(CityReading r)
        {
            Directory.CreateDirectory(Folder);
            var id = CityId(r.CityName);
            var snapshotPath = Path.Combine(Folder, id + ".snapshot.json");
            var seq = PreviousSeq(snapshotPath) + 1;
            var bytes = Bytes(ToSnapshot(r, seq));
            WriteAtomic(snapshotPath, bytes);
            WriteAtomic(Path.Combine(Folder, id + ".reading.json"), Bytes(r));
            return (snapshotPath, seq, Sha256(bytes));
        }

        public static byte[] Bytes(object value) =>
            new UTF8Encoding(false).GetBytes(JsonConvert.SerializeObject(value, Json).Replace("\r\n", "\n") + "\n");

        private static int PreviousSeq(string path)
        {
            try
            {
                if (!File.Exists(path)) return 0;
                return JsonConvert.DeserializeObject<CitySnapshot>(File.ReadAllText(path), Json)?.Seq ?? 0;
            }
            catch (Exception ex)
            {
                Mod.Log.Warn($"could not read the previous seq from {path} ({ex.GetType().Name}: {ex.Message}); starting again at 1");
                return 0;
            }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            var tmp = path + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        public static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(bytes).Select(b => b.ToString("x2")));
        }
    }
}
