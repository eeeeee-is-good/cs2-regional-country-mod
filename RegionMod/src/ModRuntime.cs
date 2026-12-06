using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;

namespace Regions.Mod
{
    /// <summary>
    /// The loaded city, as the mod sees it. This is the ONLY way the mod reaches the game. In the simulator the game
    /// stand-in implements it; in CS2 a game adapter will, each member backed by a verified hook (docs/GAME_HOOKS.md).
    /// </summary>
    public interface IGameCity
    {
        string CityId { get; }

        /// <summary>The city's figures now: per good output, use, capacity and companies; per people group population,
        /// employed and jobs; homes; its outside connections (V-06, V-10 to V-13, V-23). Seq and day are left 0 and null.</summary>
        CitySnapshot ReadFigures();

        /// <summary>What the game itself charges for imports of a good, without the mod.</summary>
        double DefaultImportPrice(string good);

        /// <summary>What the game itself pays for exports of a good, without the mod.</summary>
        double DefaultExportPrice(string good);

        /// <summary>What the city pays for imports of a good; null = the game's own price (V-17).</summary>
        void SetImportPrice(string good, double? price);

        /// <summary>What the city's exports of a good sell for; null = the game's own price (V-36).</summary>
        void SetExportPrice(string good, double? price);
    }

    /// <summary>
    /// The mod. Called by the game (or the simulator's play session) when a city loads, once per in-game day, when the
    /// city is saved and when it closes. Keeps everything in its region storage, and touches the game only through
    /// <see cref="IGameCity"/>, each effect switched by settings.Effects and bounded by MaxPriceChange.
    ///
    /// Each day: price every city (the loaded one from its live figures, the closed ones from the mod's estimates),
    /// step the applied prices, set the loaded city's import and export prices, and move the closed cities on.
    /// </summary>
    public sealed class ModRuntime
    {
        private readonly LandedCostEngine _engine = new LandedCostEngine();

        public ModRuntime(IRegionStorage storage) => Storage = storage;

        public IRegionStorage Storage { get; }
        public RegionClock Clock => Storage.ReadClock();

        /// <summary>
        /// Sets up a new region on day 0: publishes every city's figures, and starts the mod's estimate of each from
        /// them (with the people groups' default populations when a city reports no people).
        /// </summary>
        public static ModRuntime StartRegion(IRegionStorage storage, RegionManifest manifest, IEnumerable<CitySnapshot> snapshots)
        {
            storage.WriteRegion(manifest);
            foreach (var snapshot in snapshots.OrderBy(s => s.CityId, StringComparer.Ordinal))
            {
                storage.WriteCity(snapshot);
                storage.WriteEstimate(Estimate(snapshot, manifest.Parameters));
            }
            storage.WriteClock(new RegionClock());
            return new ModRuntime(storage);
        }

        /// <summary>The mod's model of a city built from its figures; default populations if it reports none.</summary>
        public static CityModel Estimate(CitySnapshot figures, ModelParameters settings)
        {
            var city = CityModel.FromSnapshot(figures, settings);
            if (city.People.Count == 0) PeopleDynamics.Attach(city, settings);
            return city;
        }

        /// <summary>A city has been loaded in the game.</summary>
        public void OnCityLoaded(IGameCity game)
        {
            var clock = Clock;
            if (clock.Loaded != null) throw new InvalidOperationException($"{clock.Loaded} is loaded; close it first");
            // The mod now sees the real city. (Plan step 7: first catch it up on what happened while it was closed.)
            Storage.WriteEstimate(Estimate(game.ReadFigures(), Storage.ReadRegion().Parameters));
            Storage.WriteClock(new RegionClock { Day = clock.Day, Loaded = game.CityId, LoadedSince = clock.Day });
        }

        /// <summary>
        /// One in-game day, before the game simulates it: prices for every city, the loaded city's effects, and the closed
        /// cities moved on. Returns the applied prices of the day.
        /// </summary>
        public SignalState OnDay(IGameCity game)
        {
            var clock = Clock;
            if (clock.Loaded != game.CityId) throw new InvalidOperationException($"{game.CityId} is not the loaded city");
            var region = Storage.ReadRegion();
            var settings = region.Parameters;
            var published = Storage.ReadCities().ToDictionary(s => s.CityId, StringComparer.Ordinal);

            // Every city as the mod sees it today: the loaded one live, the closed ones as estimates.
            var live = game.ReadFigures();
            var closed = region.Cities.Where(c => c.CityId != game.CityId)
                .Select(c => Storage.ReadEstimate(c.CityId)).Where(c => c != null).Select(c => c!)
                .OrderBy(c => c.CityId, StringComparer.Ordinal).ToList();
            var snapshots = new List<CitySnapshot>();
            if (published.TryGetValue(game.CityId, out var own))
                snapshots.Add(WithIdentity(live, own.Seq, clock.Day));
            snapshots.AddRange(closed.Where(c => published.ContainsKey(c.CityId))
                .Select(c => c.ToSnapshot(published[c.CityId], published[c.CityId].Seq, clock.Day)));

            var signals = SignalPlanner.Step(Storage.ReadSignals(), new RegionState(region, snapshots), _engine);
            CitySignal? Signal(string city, string good) => signals.Signals.FirstOrDefault(s => s.CityId == city && s.ResourceId == good);

            // The loaded city: its import and export prices follow the region, within bounds, if switched on.
            foreach (var good in settings.Goods)
            {
                var s = Signal(game.CityId, good.Id);
                game.SetImportPrice(good.Id, settings.Effects.ImportPrices && s?.Buy.Applied is double buy
                    ? Bound(buy, game.DefaultImportPrice(good.Id), settings.Effects.MaxPriceChange) : (double?)null);
                game.SetExportPrice(good.Id, settings.Effects.ExportPrices && s?.Sell.Applied is double sell
                    ? Bound(sell, game.DefaultExportPrice(good.Id), settings.Effects.MaxPriceChange) : (double?)null);
            }

            // The closed cities move on in the mod's estimates.
            foreach (var city in closed)
                GoodsDynamics.Step(city, settings, g => Signal(city.CityId, g)?.Buy.Applied, g => Signal(city.CityId, g)?.Sell.Applied);
            PeopleDynamics.Step(closed, region, (c, g) => Signal(c, g)?.Sell.Applied);

            Storage.WriteSignals(signals);
            foreach (var city in closed) Storage.WriteEstimate(city);
            Storage.WriteClock(new RegionClock { Day = clock.Day + 1, Loaded = clock.Loaded, LoadedSince = clock.LoadedSince });
            return signals;
        }

        /// <summary>The loaded city has been saved: publish its figures, and the mod's estimate of it starts from them.</summary>
        public void OnCitySaved(IGameCity game)
        {
            var clock = Clock;
            var figures = game.ReadFigures();
            var previous = Storage.ReadCities().Single(s => s.CityId == game.CityId);
            Storage.WriteCity(WithIdentity(figures, previous.Seq + 1, clock.Day));
            Storage.WriteEstimate(Estimate(figures, Storage.ReadRegion().Parameters));
        }

        /// <summary>The loaded city has been closed. If it was not saved, what was played never happened as far as the
        /// region knows: the estimate goes back to its last published figures.</summary>
        public void OnCityClosed(IGameCity game, bool saved)
        {
            var clock = Clock;
            if (!saved)
            {
                var published = Storage.ReadCities().Single(s => s.CityId == game.CityId);
                Storage.WriteEstimate(Estimate(published, Storage.ReadRegion().Parameters));
            }
            Storage.WriteClock(new RegionClock { Day = clock.Day });
        }

        /// <summary>A price kept within MaxPriceChange of the game's own price.</summary>
        public static double Bound(double price, double gamePrice, double maxChange) =>
            Math.Max(gamePrice * Math.Max(0, 1 - maxChange), Math.Min(gamePrice * (1 + maxChange), price));

        private static CitySnapshot WithIdentity(CitySnapshot figures, int seq, double? day) => new CitySnapshot
        {
            Version = figures.Version, CityId = figures.CityId, Seq = seq, GameDays = day,
            Resources = figures.Resources, OutsideConnections = figures.OutsideConnections, People = figures.People, Housing = figures.Housing,
        };
    }
}
