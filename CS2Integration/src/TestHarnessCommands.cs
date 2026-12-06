using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Regions.CS2Integration
{
    /// <summary>
    /// Commands for the shared CS2 test harness (its README, "Add your mod's own commands"). The harness finds this class by
    /// name once a city has loaded; the mod needs no reference to it and works without it. Read only, like the mod.
    ///   regions-read    reads the city now; logs the summary and one line per good ("QA good ...")
    ///   regions-write   reads and writes the city's files (as a save does), and copies both into the harness's out folder
    /// </summary>
    internal static class TestHarnessCommands
    {
        public static void RegisterTestCommands(IDictionary<string, object> harness)
        {
            var add = (Action<string, string, Func<string, Func<bool>?>>)harness["addCommand"];
            var log = (Action<string>)harness["log"];
            var fail = (Action<string>)harness["fail"];
            var outFolder = harness.TryGetValue("outFolder", out var o) ? o as string : null;

            add("regions-read", "regions-read: read the loaded city now and log what was read", _ =>
            {
                var reader = CityReaderSystem.Instance;
                var r = reader?.ReadNow("command");
                if (r == null) { fail("regions-read: no city reading (is a city loaded?)"); return null; }
                log($"QA city name='{r.CityName}' population={r.Population} workable={r.Workable} workers={r.CityWorkers} " +
                    $"homes={r.Homes.Sum()} free={r.FreeHomes.Sum()} goods={r.Goods.Count} tourists={r.CurrentTourists} day={r.GameDays:F2}");
                log($"QA education {string.Join(" ", r.Education)} sum={r.Education.Sum()}");
                foreach (var g in r.Goods)
                    log($"QA good {g.Resource} produced={g.Produced} used={g.UsedTotal} companies={g.UsedByCompanies} households={g.UsedByHouseholds} " +
                        $"services={g.UsedByServices} industry={g.UsedByIndustry} levelup={g.UsedByLevelUp} trade={g.ImportExport} " +
                        $"producers={g.ProducerCompanies} capacityNow={g.ProductionWithCurrentWorkers} workers={g.CurrentWorkers}/{g.MaxWorkers} shops={g.ShopCompanies}");
                return null;
            });

            add("regions-write", "regions-write: read the city and write its files, as a save does", _ =>
            {
                var reader = CityReaderSystem.Instance;
                var r = reader?.ReadNow("command");
                if (reader == null || r == null) { fail("regions-write: no city reading (is a city loaded?)"); return null; }
                var written = reader.Write(r, "command");
                if (written == null) { fail("regions-write: writing failed (see RegionsCS2Integration.log)"); return null; }
                log($"QA wrote seq={written.Value.Seq} sha256={written.Value.Sha256} path={written.Value.Path}");
                if (!string.IsNullOrEmpty(outFolder))
                {
                    var id = ReadingWriter.CityId(r.CityName);
                    File.Copy(written.Value.Path, Path.Combine(outFolder!, "snapshot.json"), true);
                    File.Copy(Path.Combine(ReadingWriter.Folder, id + ".reading.json"), Path.Combine(outFolder!, "reading.json"), true);
                }
                return null;
            });
        }
    }
}
