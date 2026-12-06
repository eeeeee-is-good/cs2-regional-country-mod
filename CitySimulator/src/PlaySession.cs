using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;

namespace Regions.Simulator
{
    /// <summary>The region's clock: how many in-game days have been played in any city, and which city is loaded.</summary>
    public sealed class RegionClock
    {
        public int Day { get; set; }
        /// <summary>The city being played, or null when none is loaded.</summary>
        public string? Loaded { get; set; }
        /// <summary>The day the loaded city was loaded.</summary>
        public int LoadedSince { get; set; }
    }

    /// <summary>
    /// What the mod keeps in its region folder, outside any save. RegionStore's RegionFolder keeps it on disk;
    /// MemoryRegionStorage keeps it in memory (sandbox and tests). Same data either way.
    /// </summary>
    public interface IRegionStorage
    {
        RegionManifest ReadRegion();
        void WriteRegion(RegionManifest manifest);
        /// <summary>Each city's latest published figures (written when the city is saved).</summary>
        IReadOnlyList<CitySnapshot> ReadCities();
        /// <summary>Accepts only a newer seq than the one stored, so an older save never overwrites newer figures.</summary>
        void WriteCity(CitySnapshot snapshot);
        SignalState? ReadSignals();
        void WriteSignals(SignalState signals);
        RegionClock ReadClock();
        void WriteClock(RegionClock clock);
        /// <summary>The mod's own estimate of a city as it is now (the closed cities move on with the region).</summary>
        CityModel? ReadEstimate(string cityId);
        void WriteEstimate(CityModel city);
    }

    public sealed class MemoryRegionStorage : IRegionStorage
    {
        public RegionManifest Region { get; set; } = new RegionManifest();
        public SortedDictionary<string, CitySnapshot> Cities { get; set; } = new SortedDictionary<string, CitySnapshot>(StringComparer.Ordinal);
        public SignalState? Signals { get; set; }
        public RegionClock Clock { get; set; } = new RegionClock();
        public SortedDictionary<string, CityModel> Estimates { get; set; } = new SortedDictionary<string, CityModel>(StringComparer.Ordinal);

        public RegionManifest ReadRegion() => Region;
        public void WriteRegion(RegionManifest manifest) => Region = manifest;
        public IReadOnlyList<CitySnapshot> ReadCities() => Cities.Values.ToList();
        public void WriteCity(CitySnapshot snapshot)
        {
            if (Region.Cities.All(c => c.CityId != snapshot.CityId)) throw new ArgumentException($"city '{snapshot.CityId}' is not in the region");
            if (Cities.TryGetValue(snapshot.CityId, out var current) && snapshot.Seq <= current.Seq)
                throw new ArgumentException($"city '{snapshot.CityId}': seq {snapshot.Seq} is not newer than the saved {current.Seq}");
            Cities[snapshot.CityId] = snapshot;
        }
        public SignalState? ReadSignals() => Signals;
        public void WriteSignals(SignalState signals) => Signals = signals;
        public RegionClock ReadClock() => Clock;
        public void WriteClock(RegionClock clock) => Clock = clock;
        public CityModel? ReadEstimate(string cityId) => Estimates.TryGetValue(cityId, out var c) ? c : null;
        public void WriteEstimate(CityModel city) => Estimates[city.CityId] = city;
    }

    /// <summary>A city's save file in the stand-in game: the whole city as it was on the day it was saved.</summary>
    public sealed class SavedCity
    {
        public int Day { get; set; }
        public CityModel City { get; set; } = new CityModel();
    }

    /// <summary>
    /// The stand-in game's side: one save file per city, and the city that is open right now (unsaved changes
    /// included). SIMULATOR ONLY: in CS2 these are the real save files and the running game.
    /// </summary>
    public sealed class GameSaves
    {
        public SortedDictionary<string, SavedCity> Saves { get; set; } = new SortedDictionary<string, SavedCity>(StringComparer.Ordinal);
        /// <summary>The loaded city as it is now in the running game; null when none is loaded.</summary>
        public CityModel? Running { get; set; }
    }

    /// <summary>A change made during play: the world price of a good, and one city's capacity and use of it, by a percentage.</summary>
    public sealed class RegionChange
    {
        public string Good { get; set; } = "";
        public double WorldPricePercent { get; set; }
        public string? CityId { get; set; }
        public double CapacityPercent { get; set; }
        public double UsePercent { get; set; }
    }

    /// <summary>One city and good on one played day.</summary>
    public sealed class CityDay
    {
        public string CityId { get; set; } = "";
        public string Good { get; set; } = "";
        /// <summary>True for the city being played; false for closed cities, which are the mod's estimates.</summary>
        public bool Loaded { get; set; }
        public double? BuyTarget { get; set; }
        public double? BuyApplied { get; set; }
        public double? SellApplied { get; set; }
        public double? Output { get; set; }
        public double? Use { get; set; }
        public double? Capacity { get; set; }
        public double? Companies { get; set; }
        public double? Population { get; set; }
        public double? Unemployment { get; set; }
        public double? CommutersIn { get; set; }
    }

    public sealed class DayRecord
    {
        public int Day { get; set; }
        public string? Loaded { get; set; }
        /// <summary>Sorted by (CityId, Good).</summary>
        public List<CityDay> Cities { get; set; } = new List<CityDay>();
        public CityDay Of(string city, string good = RegionDefaults.Steel) => Cities.Single(c => c.CityId == city && c.Good == good);
    }

    /// <summary>
    /// Playing the region the way it will be played in CS2: one city is loaded and played day by day, the others are
    /// closed and move on as the mod's estimates. Each played day is one region period:
    ///   1. the engine quotes every city: the loaded one from its live figures, closed ones from their estimates;
    ///   2. applied prices step toward the targets (settings: prices.maxStepFraction);
    ///   3. every city reacts: the loaded city in the game, closed cities in the mod's estimates;
    ///   4. people work, commute and move (between the loaded city and the closed ones too);
    ///   5. the clock moves on, and the mod's files are written.
    /// Saving the loaded city writes its game save and publishes its figures to the region folder; switching saves,
    /// closes and loads another city. Everything the mod keeps goes through <see cref="IRegionStorage"/>, so the same
    /// code runs on a real region folder. Deterministic: no randomness, fixed order.
    /// NOT YET (later plan steps): the game stand-in still behaves like the mod's model (step 4); a city loads from its
    /// own save without catching up on what was simulated while it was closed (step 7).
    /// </summary>
    public sealed class PlaySession
    {
        private readonly LandedCostEngine _engine = new LandedCostEngine();

        public PlaySession(IRegionStorage mod, GameSaves game)
        {
            Mod = mod;
            Game = game;
        }

        public IRegionStorage Mod { get; }
        public GameSaves Game { get; }
        public RegionClock Clock => Mod.ReadClock();
        public ModelParameters Settings => Mod.ReadRegion().Parameters;

        /// <summary>
        /// Starts a region on day 0: every city gets a game save built from its figures (with the people groups' default
        /// populations), publishes those figures, and the mod's estimate of it starts from the same place.
        /// </summary>
        public static PlaySession Start(IRegionStorage mod, GameSaves game, RegionManifest manifest, IEnumerable<CitySnapshot> snapshots)
        {
            mod.WriteRegion(manifest);
            foreach (var snapshot in snapshots.OrderBy(s => s.CityId, StringComparer.Ordinal))
            {
                var city = CityModel.FromSnapshot(snapshot, manifest.Parameters);
                PeopleDynamics.Attach(city, manifest.Parameters);
                game.Saves[city.CityId] = new SavedCity { Day = 0, City = city.Clone() };
                mod.WriteCity(snapshot);
                mod.WriteEstimate(city.Clone());
            }
            mod.WriteClock(new RegionClock());
            return new PlaySession(mod, game);
        }

        /// <summary>Opens a city's save in the game. Only one city can be loaded at a time.</summary>
        public void Load(string cityId)
        {
            var clock = Clock;
            if (clock.Loaded != null) throw new InvalidOperationException($"{clock.Loaded} is loaded; close or switch first");
            if (!Game.Saves.TryGetValue(cityId, out var save)) throw new ArgumentException($"no save for city '{cityId}'");
            Game.Running = save.City.Clone();
            // The mod now sees the real city. (Plan step 7: first catch it up on what happened while it was closed.)
            Mod.WriteEstimate(Game.Running.Clone());
            Mod.WriteClock(new RegionClock { Day = clock.Day, Loaded = cityId, LoadedSince = clock.Day });
        }

        /// <summary>Plays the loaded city for some days. Returns one record per day.</summary>
        public List<DayRecord> Play(int days)
        {
            if (Clock.Loaded == null) throw new InvalidOperationException("load a city first");
            if (days < 0) throw new ArgumentOutOfRangeException(nameof(days));
            var records = new List<DayRecord>();
            for (var i = 0; i < days; i++) records.Add(Day());
            return records;
        }

        /// <summary>Saves the loaded city: the game writes its save, and the mod publishes its figures.</summary>
        public void Save()
        {
            var clock = Clock;
            var live = Game.Running ?? throw new InvalidOperationException("no city is loaded");
            Game.Saves[live.CityId] = new SavedCity { Day = clock.Day, City = live.Clone() };
            var previous = Mod.ReadCities().Single(s => s.CityId == live.CityId);
            Mod.WriteCity(live.ToSnapshot(previous, previous.Seq + 1, clock.Day));
            Mod.WriteEstimate(live.Clone());
        }

        /// <summary>Closes the loaded city, saving it first unless told not to (then the days played are lost to the save).</summary>
        public void Close(bool save = true)
        {
            var clock = Clock;
            if (clock.Loaded == null) return;
            if (save) Save();
            else Mod.WriteEstimate(Game.Saves[clock.Loaded].City.Clone()); // unsaved play never happened as far as the region knows
            Game.Running = null;
            Mod.WriteClock(new RegionClock { Day = clock.Day });
        }

        /// <summary>Saves and closes the loaded city, then loads another.</summary>
        public void Switch(string cityId)
        {
            Close(save: true);
            Load(cityId);
        }

        /// <summary>
        /// Makes a change now: the world price of a good, and one city's capacity and use of it. The loaded city changes
        /// in the game; a closed city changes in the mod's estimate (its save is untouched until it is played again).
        /// </summary>
        public void Apply(RegionChange change)
        {
            var region = Mod.ReadRegion();
            var good = region.Parameters.Goods.FirstOrDefault(g => g.Id == change.Good) ?? throw new ArgumentException($"'{change.Good}' is not in the goods list");
            good.WorldPrice *= 1 + change.WorldPricePercent / 100;
            Mod.WriteRegion(region);
            if (change.CityId == null) return;
            var loaded = Clock.Loaded == change.CityId;
            var city = loaded ? Game.Running! : Mod.ReadEstimate(change.CityId) ?? throw new ArgumentException($"unknown city '{change.CityId}'");
            var capacity = 1 + change.CapacityPercent / 100;   // a fire or new plants: companies, their buildings and output
            foreach (var ind in city.Industries.Values.Where(i => i.Good == change.Good))
            {
                ind.Companies *= capacity; ind.Space *= capacity; ind.BaseOutput *= capacity;
            }
            var use = 1 + change.UsePercent / 100;             // a recession or a boom in what the city uses
            if (city.Uses.TryGetValue(change.Good, out var u))
            {
                u.BusinessUse *= use; u.HouseholdBaseUse *= use; u.InitialHouseholdUse *= use;
            }
            if (!loaded) Mod.WriteEstimate(city);
        }

        private DayRecord Day()
        {
            var clock = Clock;
            var region = Mod.ReadRegion();
            var settings = region.Parameters;
            var published = Mod.ReadCities().ToDictionary(s => s.CityId, StringComparer.Ordinal);

            // Every city as the mod sees it today: the loaded one live from the game, the closed ones as estimates.
            var cities = new SortedDictionary<string, CityModel>(StringComparer.Ordinal);
            foreach (var entry in region.Cities)
            {
                var model = entry.CityId == clock.Loaded ? Game.Running : Mod.ReadEstimate(entry.CityId);
                if (model != null) cities[entry.CityId] = model;
            }
            var snapshots = cities.Values.Where(c => published.ContainsKey(c.CityId))
                .Select(c => c.ToSnapshot(published[c.CityId], published[c.CityId].Seq, clock.Day)).ToList();

            var signals = SignalPlanner.Step(Mod.ReadSignals(), new RegionState(region, snapshots), _engine);
            CitySignal? Signal(string city, string good) => signals.Signals.FirstOrDefault(s => s.CityId == city && s.ResourceId == good);

            foreach (var city in cities.Values)
                GoodsDynamics.Step(city, settings, g => Signal(city.CityId, g)?.Buy.Applied, g => Signal(city.CityId, g)?.Sell.Applied);
            PeopleDynamics.Step(cities.Values.ToList(), region, (c, g) => Signal(c, g)?.Sell.Applied);

            var next = new RegionClock { Day = clock.Day + 1, Loaded = clock.Loaded, LoadedSince = clock.LoadedSince };
            Mod.WriteSignals(signals);
            Mod.WriteClock(next);
            foreach (var city in cities.Values.Where(c => c.CityId != clock.Loaded)) Mod.WriteEstimate(city);

            var record = new DayRecord { Day = next.Day, Loaded = clock.Loaded };
            foreach (var city in cities.Values)
                foreach (var good in settings.Goods.Select(g => g.Id))
                {
                    var makes = city.Industries.Values.Any(i => i.Good == good);
                    var uses = city.Uses.ContainsKey(good);
                    var s = Signal(city.CityId, good);
                    if (!makes && !uses && s?.Buy.Applied == null) continue;
                    var people = city.People.Count > 0;
                    record.Cities.Add(new CityDay
                    {
                        CityId = city.CityId, Good = good, Loaded = city.CityId == clock.Loaded,
                        BuyTarget = s?.Buy.Target, BuyApplied = s?.Buy.Applied, SellApplied = s?.Sell.Applied,
                        Output = makes ? city.Output(good) : (double?)null,
                        Use = uses ? city.Use(good) : (double?)null,
                        Capacity = makes ? city.Capacity(good) : (double?)null,
                        Companies = makes ? city.Companies(good) : (double?)null,
                        Population = people ? city.TotalPopulation() : (double?)null,
                        Unemployment = people ? city.UnemploymentRate() * 100 : (double?)null,
                        CommutersIn = people ? city.CommutersIn : (double?)null,
                    });
                }
            return record;
        }
    }
}
