using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Colossal.Logging;
using Colossal.PSI.Environment;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;
using Regions.Contracts;

namespace Regions.CS2Integration
{
    /// <summary>
    /// B0 runtime spikes, run once from OnLoad. Each logs "[V-xx] PASS ..." or "[V-xx] FAIL" and can never
    /// crash the game: every spike runs inside its own try/catch, and the methods that touch Contracts or
    /// Newtonsoft types are separate, non-inlined methods, so a missing assembly fails that spike only.
    /// Files are written only under ModsData/Regions/_spike.
    /// </summary>
    internal static class StartupSpikes
    {
        /// <summary>V-04: EnvPath.kUserDataPath (Colossal.PSI.Common), checked in the 1.7.0f1 decompile.</summary>
        public static string SpikeFolder => Path.Combine(EnvPath.kUserDataPath, "ModsData", "Regions", "_spike");

        public static void Run(ILog log)
        {
            Spike(log, "V-02", ContractsLoad);
            Spike(log, "V-03", JsonRoundTrip);
            Spike(log, "V-04", FileIo);
        }

        private static void Spike(ILog log, string id, Func<string> run)
        {
            try { log.Info($"[{id}] PASS {run()}"); }
            catch (Exception ex) { log.Error(ex, $"[{id}] FAIL {ex.GetType().Name}: {ex.Message}"); }
        }

        /// <summary>V-02: a netstandard2.0 library shipped beside the mod loads and its types work.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ContractsLoad()
        {
            var asm = typeof(CitySnapshot).Assembly;
            var snapshot = new CitySnapshot { CityId = "spike", Seq = 1 };
            return $"{asm.GetName().Name} {asm.GetName().Version} loaded from {asm.Location}; " +
                   $"CitySnapshot version {snapshot.Version}; runtime {Environment.Version}";
        }

        /// <summary>
        /// V-03: the game's Newtonsoft.Json writes a CitySnapshot following Contracts/README.md rules (camelCase, enum names
        /// as strings, explicit nulls, LF, no BOM) and reads it back unchanged.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string JsonRoundTrip()
        {
            var settings = new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                Converters = new List<JsonConverter> { new StringEnumConverter() },
                NullValueHandling = NullValueHandling.Include,
                MissingMemberHandling = MissingMemberHandling.Error,
                Formatting = Formatting.Indented,
            };
            // Placeholder content: nothing is read from the city here. Unknown stays null, never zero.
            var snapshot = new CitySnapshot
            {
                CityId = "spike",
                Seq = 1,
                Resources = new List<ResourceObservation> { new ResourceObservation { ResourceId = "Steel" } },
                OutsideConnections = new List<OutsideConnectionInfo>
                {
                    new OutsideConnectionInfo { EndpointKey = "road-1", Kind = ConnectionKind.Transport, TransportModes = new List<TransportMode> { TransportMode.Road } },
                },
            };
            var text = JsonConvert.SerializeObject(snapshot, settings).Replace("\r\n", "\n") + "\n";
            var back = JsonConvert.DeserializeObject<CitySnapshot>(text, settings)
                       ?? throw new InvalidDataException("deserialized to null");
            var again = JsonConvert.SerializeObject(back, settings).Replace("\r\n", "\n") + "\n";
            if (again != text) throw new InvalidDataException("round trip changed the JSON text");
            if (!text.Contains("\"capacityEstimatePerGameDay\": null")) throw new InvalidDataException("explicit nulls are missing");
            if (!text.Contains("\"kind\": \"Transport\"")) throw new InvalidDataException("enum is not written as its name");

            Directory.CreateDirectory(SpikeFolder);
            var bytes = new UTF8Encoding(false).GetBytes(text);
            var path = Path.Combine(SpikeFolder, "spike.1.json");
            File.WriteAllBytes(path, bytes);
            return $"Newtonsoft {typeof(JsonConvert).Assembly.GetName().Version} round-tripped a CitySnapshot; wrote {bytes.Length} bytes to {path}, sha256 {Sha256(bytes)}";
        }

        /// <summary>V-04: create, atomically replace and read back a file under ModsData.</summary>
        private static string FileIo()
        {
            Directory.CreateDirectory(SpikeFolder);
            var target = Path.Combine(SpikeFolder, "io-probe.txt");
            var tmp = target + ".tmp";
            for (var i = 1; i <= 2; i++) // first pass creates, second pass replaces
            {
                var content = $"io probe pass {i}\n";
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(target)) File.Replace(tmp, target, null);
                else File.Move(tmp, target);
                var read = File.ReadAllText(target);
                if (read != content) throw new IOException($"pass {i}: read back '{read}'");
            }
            if (File.Exists(tmp)) throw new IOException("temp file left behind");
            return $"created and atomically replaced {target}";
        }

        private static string Sha256(byte[] bytes)
        {
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (var b in sha.ComputeHash(bytes)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
