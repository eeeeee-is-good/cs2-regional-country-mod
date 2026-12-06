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
                    $"homes={r.Homes.Sum()} free={r.FreeHomes.Sum()} goods={r.Goods.Count} tourists={r.CurrentTourists} day={r.GameDays:F2} connections={r.Connections.Count} priced={r.Goods.Count(g => g.Price > 0)}");
                foreach (var c in r.Connections) log($"QA connection {c.Key} modes={string.Join("/", c.Modes)} goods={c.Goods}");
                log($"QA education {string.Join(" ", r.Education)} sum={r.Education.Sum()}");
                foreach (var g in r.Goods)
                    log($"QA good {g.Resource} produced={g.Produced} used={g.UsedTotal} companies={g.UsedByCompanies} households={g.UsedByHouseholds} " +
                        $"services={g.UsedByServices} industry={g.UsedByIndustry} levelup={g.UsedByLevelUp} trade={g.ImportExport} " +
                        $"producers={g.ProducerCompanies} capacityNow={g.ProductionWithCurrentWorkers} workers={g.CurrentWorkers}/{g.MaxWorkers} shops={g.ShopCompanies}");
                return null;
            });

            add("regions-view", "regions-view: log what the region means for the loaded city (the panel's figures)", _ =>
            {
                var reader = CityReaderSystem.Instance;
                if (reader?.ReadNow("command") == null) { fail("regions-view: no city reading"); return null; }
                var region = reader.Region;
                var view = reader.LastView;
                log(region == null ? "QA region none" : $"QA region id={region.Manifest.RegionId} city={region.CityId} cities={region.Manifest.Cities.Count} links={region.Manifest.Links.Count}");
                if (view == null) return null;
                log($"QA view neighbours={view.Neighbours.Count} goods={view.Goods.Count} fromRegion={view.Goods.Count(g => g.BestFrom != null && !g.BestFrom.StartsWith("world"))} problems={view.Problems.Count}");
                foreach (var n in view.Neighbours) log($"QA neighbour {n.CityId} population={n.Population} seq={n.Seq} links={string.Join("/", n.Links)}");
                foreach (var g in view.Goods.Where(g => g.Use > 0)) log($"QA goodview {g.Good} use={g.Use} from='{g.BestFrom}' price={g.BestPrice:F1} world={g.WorldPrice:F1} sellers={string.Join("/", g.Sellers)}");
                foreach (var p in view.Problems) log($"QA problem {p}");
                if (!string.IsNullOrEmpty(outFolder)) File.WriteAllBytes(Path.Combine(outFolder!, "view-" + view.CityId + ".json"), ReadingWriter.Bytes(view));
                return null;
            });

            add("regions-panel", "regions-panel open|close: open or close the Region panel", args =>
            {
                RegionUISystem.PanelOpen = !string.Equals(args?.Trim(), "close", StringComparison.OrdinalIgnoreCase);
                log($"QA panel open={RegionUISystem.PanelOpen}");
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
