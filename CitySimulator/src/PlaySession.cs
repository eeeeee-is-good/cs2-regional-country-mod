using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;
using Regions.Mod;

namespace Regions.Simulator
{
    /// <summary>A city's save file in the stand-in game: the whole city as it was on the day it was saved.</summary>
    public sealed class SavedCity
    {
        public int Day { get; set; }
        public CityModel City { get; set; } = new CityModel();
    }

    /// <summary>
    /// The stand-in game's side: one save file per city, the city that is open right now (unsaved changes included), and
    /// each city's identity (its outside connections, which the game knows). SIMULATOR ONLY: in CS2 these are the real
    /// save files and the running game.
    /// </summary>
    public sealed class GameSaves
    {
        public SortedDictionary<string, SavedCity> Saves { get; set; } = new SortedDictionary<string, SavedCity>(StringComparer.Ordinal);
        /// <summary>The loaded city as it is now in the running game; null when none is loaded.</summary>
        public CityModel? Running { get; set; }
        public SortedDictionary<string, CitySnapshot> Identities { get; set; } = new SortedDictionary<string, CitySnapshot>(StringComparer.Ordinal);
    }

    /// <summary>A change made during play: the world price of a good, and one city's capacity and use of it and its zoning,
    /// by a percentage.</summary>
    public sealed class RegionChange
    {
        public string Good { get; set; } = "";
        public double WorldPricePercent { get; set; }
        public string? CityId { get; set; }
        public double CapacityPercent { get; set; }
        public double UsePercent { get; set; }
        /// <summary>Zoning: land zoned for homes changes by this much. Homes are then built as demand allows; built homes
        /// are never demolished.</summary>
        public double HomesPercent { get; set; }
        /// <summary>Step 9f: zoning in people, added after HomesPercent: how a player zones homes in a city that has none
        /// zoned yet (a new, empty city), where a percentage of nothing is nothing.</summary>
        public double HomesAdded { get; set; }
        /// <summary>Zoning: land zoned for industry (industrial zone, in company slots) changes by this much. Companies then
        /// open into it where there is local demand for their goods and idle workers can staff them. (Before step 9d it
        /// changed the room of all the city's industries.)</summary>
        public double IndustryPercent { get; set; }
        /// <summary>Zoning: land for extractors (farms, mines, oil wells). They open whenever a lot is free and they are busy.</summary>
        public double ExtractionPercent { get; set; }
        /// <summary>Zoning: commercial land, for shops. They open where residents spend more than the shops can serve.</summary>
        public double CommercialPercent { get; set; }
        /// <summary>Zoning: office land. Offices open where their good is in demand and graduates are free.</summary>
        public double OfficePercent { get; set; }

        public double ZonePercent(ZoneType zone) => zone switch
        {
            ZoneType.Extraction => ExtractionPercent,
            ZoneType.Commercial => CommercialPercent,
            ZoneType.Office => OfficePercent,
            _ => IndustryPercent,
        };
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
        /// <summary>The region's price to buy, for the loaded city: information when the mod does not apply it (it is
        /// not dearer than the game's own, or imports are switched off). The same as BuyApplied for closed cities.</summary>
        public double? RegionBuy { get; set; }
        /// <summary>The region's selling price, for the loaded city: information only (the game pays a fixed price for
        /// exports). The same as SellApplied for closed cities.</summary>
        public double? RegionSell { get; set; }
        public double? Output { get; set; }
        public double? Use { get; set; }
        public double? Capacity { get; set; }
        public double? Companies { get; set; }
        public double? Population { get; set; }
        /// <summary>Homes, in people.</summary>
        public double? Homes { get; set; }
        /// <summary>Land zoned for homes, in people.</summary>
        public double? ZonedHomes { get; set; }
        public double? Unemployment { get; set; }
        public double? CommutersIn { get; set; }
        /// <summary>ESTIMATED demand per zone, -100 to 100 (step 9d): the stand-in's own for the loaded city (as the game's
        /// bars, V-38), the mod's estimate for closed cities. The same on every good of a city.</summary>
        public double? DemandResidential { get; set; }
        public double? DemandCommercial { get; set; }
        public double? DemandIndustrial { get; set; }
        public double? DemandOffice { get; set; }
        /// <summary>Shops' jobs and city service jobs, all groups.</summary>
        public double? ShopJobs { get; set; }
        public double? ServiceJobs { get; set; }
        /// <summary>Visiting per day (step 9e), ESTIMATES, the same on every good of a city: residents of the region's other
        /// cities visiting (day trips and overnight stays), tourists from abroad, and residents away visiting other cities
        /// (the loaded city's are the game's own Travel trips). Nobody moves.</summary>
        public double? VisitorsIn { get; set; }
        public double? TouristsIn { get; set; }
        public double? VisitorsOut { get; set; }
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
    /// Plays the region the way it will be played in CS2: one city is loaded in the game (the stand-in, <see cref="GameCity"/>)
    /// and the mod (<see cref="ModRuntime"/>) runs alongside it, reaching it only through <see cref="IGameCity"/>.
    /// Each played day: the mod prices every city, sets the loaded city's effects and moves the closed cities on; then the
    /// game simulates the day. Saving writes the game's save and lets the mod publish the city's figures; switching saves,
    /// closes and loads another city. Deterministic: no randomness, fixed order.
    /// When a city loads, it catches up on what happened while it was closed (ModRuntime.OnCityLoaded, settings: catchUp).
    /// </summary>
    public sealed class PlaySession
    {
        public PlaySession(IRegionStorage mod, GameSaves game)
        {
            Mod = new ModRuntime(mod);
            Game = game;
        }

        public ModRuntime Mod { get; }
        public IRegionStorage Storage => Mod.Storage;
        public GameSaves Game { get; }
        public RegionClock Clock => Mod.Clock;
        public ModelParameters Settings => Storage.ReadRegion().Parameters;

        /// <summary>
        /// Starts a region on day 0: the mod publishes every city's figures and starts its estimates; every city gets a game
        /// save that starts from the same place.
        /// </summary>
        public static PlaySession Start(IRegionStorage mod, GameSaves game, RegionManifest manifest, IEnumerable<CitySnapshot> snapshots)
        {
            var list = snapshots.OrderBy(s => s.CityId, StringComparer.Ordinal).ToList();
            ModRuntime.StartRegion(mod, manifest, list);
            foreach (var snapshot in list)
            {
                game.Identities[snapshot.CityId] = snapshot;
                game.Saves[snapshot.CityId] = new SavedCity { Day = 0, City = mod.ReadEstimate(snapshot.CityId)!.Clone() };
            }
            return new PlaySession(mod, game);
        }

        /// <summary>The loaded city in the game; null when none is loaded.</summary>
        public GameCity? Loaded => Game.Running == null ? null : new GameCity(Game.Running, Game.Identities[Game.Running.CityId], () => Settings);

        /// <summary>Opens a city's save in the game. Only one city can be loaded at a time. Returns what it catches up on.</summary>
        public CatchUpPlan? Load(string cityId)
        {
            if (Clock.Loaded != null) throw new InvalidOperationException($"{Clock.Loaded} is loaded; close or switch first");
            if (!Game.Saves.TryGetValue(cityId, out var save)) throw new ArgumentException($"no save for city '{cityId}'");
            Game.Running = save.City.Clone();
            return Mod.OnCityLoaded(Loaded!);
        }

        /// <summary>What a closed city would catch up on if it were loaded now. Changes nothing.</summary>
        public CatchUpPlan? Preview(string cityId)
        {
            if (Clock.Loaded == cityId || !Game.Saves.TryGetValue(cityId, out var save)) return null;
            return Mod.PreviewCatchUp(cityId, new GameCity(save.City.Clone(), Game.Identities[cityId], () => Settings).ReadFigures());
        }

        /// <summary>Plays the loaded city for some days. Returns one record per day.</summary>
        public List<DayRecord> Play(int days)
        {
            if (Clock.Loaded == null) throw new InvalidOperationException("load a city first");
            if (days < 0) throw new ArgumentOutOfRangeException(nameof(days));
            var records = new List<DayRecord>();
            for (var i = 0; i < days; i++)
            {
                var game = Loaded!;
                var signals = Mod.OnDay(game);
                game.AdvanceDay();
                records.Add(Record(game, signals));
            }
            return records;
        }

        /// <summary>Saves the loaded city: the game writes its save, and the mod publishes its figures.</summary>
        public void Save()
        {
            var game = Loaded ?? throw new InvalidOperationException("no city is loaded");
            Game.Saves[game.CityId] = new SavedCity { Day = Clock.Day, City = game.State.Clone() };
            Mod.OnCitySaved(game);
        }

        /// <summary>Closes the loaded city, saving it first unless told not to (then the days played are lost to the save).</summary>
        public void Close(bool save = true)
        {
            var game = Loaded;
            if (game == null) return;
            if (save) Save();
            Mod.OnCityClosed(game, save);
            Game.Running = null;
        }

        /// <summary>Saves and closes the loaded city, then loads another. Returns what it catches up on.</summary>
        public CatchUpPlan? Switch(string cityId)
        {
            Close(save: true);
            return Load(cityId);
        }

        /// <summary>
        /// Makes a change now: the world price of a good, one city's capacity and use of it, and that city's zoning for
        /// homes and industry. The loaded city changes in the game; a closed city changes in the mod's estimate (its save is
        /// untouched until it is played again).
        /// </summary>
        public void Apply(RegionChange change)
        {
            var region = Storage.ReadRegion();
            var good = region.Parameters.Goods.FirstOrDefault(g => g.Id == change.Good) ?? throw new ArgumentException($"'{change.Good}' is not in the goods list");
            good.WorldPrice *= 1 + change.WorldPricePercent / 100;
            Storage.WriteRegion(region);
            if (change.CityId == null) return;
            var loaded = Clock.Loaded == change.CityId;
            var city = loaded ? Game.Running! : Storage.ReadEstimate(change.CityId) ?? throw new ArgumentException($"unknown city '{change.CityId}'");
            var capacity = 1 + change.CapacityPercent / 100;   // a fire or new plants: companies, their buildings and output
            foreach (var ind in city.Industries.Values.Where(i => i.Good == change.Good))
            {
                // New plants come with their own zoned lots; burnt-down ones leave their lots zoned and free.
                var zone = CityModel.ZoneOf(region.Parameters, ind.IndustryId);
                var land = city.ZonedLand(zone, region.Parameters);
                city.Zoned.Set(zone, land + Math.Max(0, ind.Companies * (capacity - 1)));
                ind.Companies *= capacity; ind.BaseOutput *= capacity;
            }
            var use = 1 + change.UsePercent / 100;             // a recession or a boom in what the city uses
            if (city.Uses.TryGetValue(change.Good, out var u))
            {
                u.BusinessUse *= use; u.HouseholdBaseUse *= use; u.InitialHouseholdUse *= use;
            }
            // The player zones land: homes and companies come later, as demand allows. Zoning less never demolishes what is
            // built: it only leaves no free land.
            city.ZonedHomes = Math.Max(0, Math.Max(city.ZonedHomes, city.Housing) * (1 + change.HomesPercent / 100) + change.HomesAdded);
            foreach (ZoneType zone in Enum.GetValues(typeof(ZoneType)))
            {
                var pct = change.ZonePercent(zone);
                if (pct == 0) continue;
                var land = Math.Max(city.ZonedLand(zone, region.Parameters), city.BuiltLand(zone, region.Parameters));
                city.Zoned.Set(zone, Math.Max(0, land * (1 + pct / 100)));
            }
            if (!loaded) Storage.WriteEstimate(city);
        }

        /// <summary>Step 9f: a city joins the region now (ModRuntime.AddCity). In the stand-in game it gets a save as of today,
        /// made from its figures.</summary>
        public void AddCity(CityEntry entry, CitySnapshot figures, IEnumerable<LinkEntry>? links = null, IEnumerable<WorldGateway>? gateways = null)
        {
            Mod.AddCity(entry, figures, links, gateways);
            Game.Identities[entry.CityId] = figures;
            Game.Saves[entry.CityId] = new SavedCity { Day = Clock.Day, City = Storage.ReadEstimate(entry.CityId)!.Clone() };
        }

        /// <summary>Step 9f: a closed city leaves the region now (ModRuntime.RemoveCity). The stand-in game forgets it too.</summary>
        public void RemoveCity(string cityId)
        {
            Mod.RemoveCity(cityId);
            Game.Saves.Remove(cityId);
            Game.Identities.Remove(cityId);
        }

        private DayRecord Record(GameCity game, SignalState signals)
        {
            var settings = Settings;
            var clock = Clock;
            var record = new DayRecord { Day = clock.Day, Loaded = clock.Loaded };
            var cities = Storage.ReadRegion().Cities.Select(c => c.CityId == game.CityId ? game.State : Storage.ReadEstimate(c.CityId))
                .Where(c => c != null).Select(c => c!).OrderBy(c => c.CityId, StringComparer.Ordinal);
            foreach (var city in cities)
                foreach (var good in settings.Goods.Select(g => g.Id))
                {
                    var makes = city.Industries.Values.Any(i => i.Good == good);
                    var uses = city.Uses.ContainsKey(good);
                    var s = signals.Signals.FirstOrDefault(x => x.CityId == city.CityId && x.ResourceId == good);
                    if (!makes && !uses && s?.Buy.Applied == null) continue;
                    var isLoaded = city.CityId == game.CityId;
                    var people = city.People.Count > 0;
                    record.Cities.Add(new CityDay
                    {
                        CityId = city.CityId, Good = good, Loaded = isLoaded,
                        BuyTarget = s?.Buy.Target,
                        // The loaded city pays what the game charges it (the region's price only with the effect on).
                        BuyApplied = isLoaded ? game.ImportPrice(good) : s?.Buy.Applied,
                        SellApplied = isLoaded ? (makes ? game.ExportPrice(good) : (double?)null) : s?.Sell.Applied,
                        RegionBuy = s?.Buy.Applied,
                        RegionSell = s?.Sell.Applied,
                        Output = makes ? city.Output(good) : (double?)null,
                        Use = uses ? city.Use(good) : (double?)null,
                        Capacity = makes ? city.Capacity(good) : (double?)null,
                        Companies = makes ? city.Companies(good) : (double?)null,
                        Population = people ? city.TotalPopulation() : (double?)null,
                        Homes = people ? city.Housing : (double?)null,
                        ZonedHomes = people ? city.ZonedHomes : (double?)null,
                        Unemployment = people ? city.UnemploymentRate() * 100 : (double?)null,
                        CommutersIn = people ? city.CommutersIn : (double?)null,
                        DemandResidential = people ? city.Demand.Residential : (double?)null,
                        DemandCommercial = people ? city.Demand.Commercial : (double?)null,
                        DemandIndustrial = people ? city.Demand.Industrial : (double?)null,
                        DemandOffice = people ? city.Demand.Office : (double?)null,
                        ShopJobs = people ? city.People.Values.Sum(g => g.ShopJobs) : (double?)null,
                        ServiceJobs = people ? city.People.Values.Sum(g => g.ServiceJobs) : (double?)null,
                        VisitorsIn = people ? city.Visits.VisitorsIn : (double?)null,
                        TouristsIn = people ? city.Visits.TouristsIn : (double?)null,
                        VisitorsOut = people ? city.Visits.DayTripsOut + city.Visits.OvernightStaysOut : (double?)null,
                    });
                }
            return record;
        }
    }
}
