using System;
using System.Linq;
using Game;
using Game.Simulation;

namespace Regions.CS2Integration
{
    /// <summary>
    /// Plan step 11: reads the loaded city once a game day and when it is saved, logs it, and writes the city's file after a
    /// save completes (ReadingWriter). It changes nothing in the game: it only reads (CityReader).
    /// Registered with UpdateSystem.UpdateAt&lt;CityReaderSystem&gt;(SystemUpdatePhase.UIUpdate) (V-05), so it runs on the main
    /// thread once a frame and does its work only when the game day changes (SimulationSystem.frameIndex, V-12).
    /// </summary>
    public partial class CityReaderSystem : GameSystemBase
    {
        /// <summary>The system the game created, for the save handler and the test commands. Set in OnCreate.</summary>
        internal static CityReaderSystem? Instance { get; private set; }

        internal CityReading? Last { get; private set; }
        private CityReading? _atSave;
        private long _lastDay = -1;

        protected override void OnCreate()
        {
            base.OnCreate();
            Instance = this;
            Mod.Log.Info("CityReaderSystem created (reads once a game day and on save; changes nothing)");
        }

        protected override void OnDestroy()
        {
            if (Instance == this) Instance = null;
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            var simulation = World.GetExistingSystemManaged<SimulationSystem>();
            if (simulation == null) return;
            // Not while a city is loading (the step 11 test read one mid-load, before the counts were rebuilt).
            if (Game.SceneFlow.GameManager.instance?.isGameLoading != false) return;
            var day = simulation.frameIndex / TimeSystem.kTicksPerDay;
            if (day == _lastDay) return;
            _lastDay = day;
            ReadNow("day");
        }

        /// <summary>Reads the city now and logs a summary. Never throws: a failed read is logged and skipped.</summary>
        internal CityReading? ReadNow(string why)
        {
            try
            {
                var reading = CityReader.Read(World);
                if (reading == null) return null;
                Last = reading;
                Mod.Log.Info($"[read] {why}: {Summary(reading)}");
                return reading;
            }
            catch (Exception ex)
            {
                Mod.Log.Error(ex, $"[read] {why}: failed ({ex.GetType().Name}: {ex.Message})");
                return null;
            }
        }

        /// <summary>GameManager.onGameSaveLoad start=true (V-05): the game is about to save; read the city as it is saved.</summary>
        internal void OnSaving(string saveName) => _atSave = ReadNow($"save '{saveName}' starting");

        /// <summary>start=false: the save finished. Write the city's file from the reading taken as it started.</summary>
        internal void OnSaved(string saveName, bool success)
        {
            var reading = _atSave;
            _atSave = null;
            if (!success) { Mod.Log.Info($"[write] save '{saveName}' failed: nothing written"); return; }
            if (reading == null) { Mod.Log.Warn($"[write] save '{saveName}': no reading taken as it started; nothing written"); return; }
            Write(reading, $"save '{saveName}'");
        }

        internal (string Path, int Seq, string Sha256)? Write(CityReading reading, string why)
        {
            try
            {
                var result = ReadingWriter.Write(reading);
                Mod.Log.Info($"[write] {why}: seq {result.Seq} to {result.Path}, sha256 {result.Sha256}");
                return result;
            }
            catch (Exception ex)
            {
                Mod.Log.Error(ex, $"[write] {why}: failed ({ex.GetType().Name}: {ex.Message})");
                return null;
            }
        }

        internal static string Summary(CityReading r)
        {
            var produced = r.Goods.Where(g => g.Produced > 0).OrderByDescending(g => g.Produced).Take(3)
                .Select(g => $"{g.Resource} {g.Produced}");
            return $"'{r.CityName}' game day {r.GameDays:F2}, population {r.Population}, " +
                   (r.HouseholdsCounted ? $"education {string.Join("/", r.Education)}, workers {r.CityWorkers} of {r.Workable} ({r.UnemploymentPercent:F1}% unemployed)"
                                        : "households not counted yet") + $", homes {r.Homes.Sum()} ({r.FreeHomes.Sum()} free), " +
                   $"demand R {string.Join("/", r.ResidentialBuildingDemand)} C {r.CommercialBuildingDemand} I {r.IndustrialBuildingDemand} " +
                   $"S {r.StorageBuildingDemand} O {r.OfficeBuildingDemand}, tourists {r.CurrentTourists}, {r.Goods.Count} goods; most made: {string.Join(", ", produced)}";
        }
    }
}
