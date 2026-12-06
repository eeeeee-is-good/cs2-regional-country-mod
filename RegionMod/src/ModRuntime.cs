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
        /// employed and jobs; homes; its outside connections (V-06, V-10 to V-13, V-23); its visiting (step 9e: residents
        /// away on trips, tourists in; V-42, read only: there is no member to set visitors, the game makes its own). Seq and
        /// day are left 0 and null.</summary>
        CitySnapshot ReadFigures();

        /// <summary>What the game itself charges for imports of a good today, without the mod (it rises with the city's
        /// imports).</summary>
        double DefaultImportPrice(string good);

        /// <summary>What the city pays for imports of a good; null = the game's own price. Never below the good's fixed
        /// price (V-17: the import cost is the fixed price plus the connection's buy cost, which the mod rewrites and which
        /// cannot be negative). There is no export price to set: the game pays a fixed price for every export (V-36 is
        /// false in CS2 1.7.0f1).</summary>
        void SetImportPrice(string good, double? price);

        /// <summary>Most people of a group who may move in today; null = no limit, as in the unmodded game (V-33).</summary>
        void SetImmigrationLimit(string group, double? peoplePerDay);

        /// <summary>Workers of a group who come in from other cities today, and who go out to work in them (V-24).</summary>
        void SetCommuters(string group, double inbound, double outbound);

        /// <summary>Makes whole companies of an industry leave; their buildings stay standing, empty (V-34).</summary>
        void RemoveCompanies(string industryId, int count);

        /// <summary>Makes people of a group move out; their homes stay standing, empty (V-35).</summary>
        void MoveOutHouseholds(string group, double people);

        /// <summary>Raises the real demand for an industry for some days, so the game grows it toward a number of
        /// companies, where there is room and staff (V-21).</summary>
        void RaiseDemand(string industryId, double targetCompanies, int days);
    }

    /// <summary>
    /// The mod. Called by the game (or the simulator's play session) when a city loads, once per in-game day, when the
    /// city is saved and when it closes. Keeps everything in its region storage, and touches the game only through
    /// <see cref="IGameCity"/>, each effect switched by settings.Effects (the import price bounded by MaxPriceChange).
    ///
    /// Each day: price every city (the loaded one from its live figures, the closed ones from the mod's estimates),
    /// step the applied prices, set the loaded city's import prices to the region's (never below the fixed price), and move the closed
    /// cities on. People:
    /// the region's population is a pool. Whoever moved into the loaded city came from the linked closed cities that
    /// offered migrants (their estimates lose them) or from abroad; whoever left it went to linked cities with free homes
    /// or abroad. The loaded city may only take in what the region has to spare (the immigration limit), and workers
    /// commute between it and closed cities nearby, adding to the traffic on the link. Visiting (step 9e): the closed
    /// cities' residents visit each other and tourists come from abroad, in the mod's estimates; the loaded city's
    /// residents' trips out are read from the game and their spending credited to the closed cities they reach; visitors
    /// add to the traffic on links. The mod never adds visitors to the loaded city, and nobody moves.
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
            var settings = Checked(manifest?.Parameters);   // step 9f: nothing is written for settings the model cannot run on
            storage.WriteRegion(manifest!);
            foreach (var snapshot in snapshots.OrderBy(s => s.CityId, StringComparer.Ordinal))
            {
                storage.WriteCity(snapshot);
                storage.WriteEstimate(Estimate(snapshot, settings));
            }
            storage.WriteClock(new RegionClock());
            return new ModRuntime(storage);
        }

        /// <summary>The settings, if the model can run on them (SettingsCheck); otherwise a RegionStateException naming every
        /// problem, before anything is changed or written (step 9f: a region file edited by hand, or damaged, stops the
        /// mod instead of running it on nonsense).</summary>
        public static ModelParameters Checked(ModelParameters? settings)
        {
            var problems = settings == null ? new List<string> { "settings are missing" } : SettingsCheck.Problems(settings);
            if (problems.Count > 0) throw new RegionStateException(problems);
            return settings!;
        }

        /// <summary>The mod's model of a city built from its figures; default populations if it reports none.</summary>
        public static CityModel Estimate(CitySnapshot figures, ModelParameters settings)
        {
            var city = CityModel.FromSnapshot(figures, settings);
            if (city.People.Count == 0) PeopleDynamics.Attach(city, settings);
            return city;
        }

        /// <summary>What would happen if this city loaded now with these figures (its save): nothing is changed.</summary>
        public CatchUpPlan? PreviewCatchUp(string cityId, CitySnapshot figures)
        {
            var settings = Storage.ReadRegion().Parameters;
            var estimate = Storage.ReadEstimate(cityId);
            if (!settings.Effects.CatchUp || estimate == null) return null;
            Clock.Outstanding.TryGetValue(cityId, out var outstanding);
            return CatchUp.Plan(cityId, CatchUp.Gap(estimate, figures, settings, outstanding), figures, settings);
        }

        /// <summary>
        /// A city has been loaded in the game. It catches up on what happened while it was closed (within the caps): the
        /// plan is started now and carried out over the first days. Returns the plan, or null when catch-up is off.
        /// </summary>
        public CatchUpPlan? OnCityLoaded(IGameCity game)
        {
            var clock = Clock;
            if (clock.Loaded != null) throw new InvalidOperationException($"{clock.Loaded} is loaded; close it first");
            var settings = Checked(Storage.ReadRegion().Parameters);
            var figures = game.ReadFigures();
            var next = clock.Copy();
            next.Loaded = game.CityId;
            next.LoadedSince = clock.Day;
            next.LoadedPopulation = Populations(figures);
            next.MigrantOffers.Clear();
            next.OwedIn.Clear();
            next.Progress = null;

            var plan = PreviewCatchUp(game.CityId, figures);
            next.Outstanding.Remove(game.CityId);
            if (plan != null)
            {
                // Step 9f: kept even when under half a person: dropping it would lose those people from the region.
                if (plan.Remaining.Companies.Count > 0 || plan.Remaining.People.Count > 0) next.Outstanding[game.CityId] = plan.Remaining;
                foreach (var kv in plan.DemandTargets) game.RaiseDemand(kv.Key, kv.Value, settings.CatchUp.DemandBoostDays);
                foreach (var kv in plan.NewcomersOwed) next.OwedIn[kv.Key] = kv.Value;
                if (plan.CompaniesLeave.Count > 0 || plan.HouseholdsLeave.Count > 0)
                    next.Progress = new CatchUpProgress
                    {
                        CityId = game.CityId, DaysLeft = Math.Max(1, settings.CatchUp.SpreadDays),
                        CompaniesLeft = new SortedDictionary<string, int>(plan.CompaniesLeave, StringComparer.Ordinal),
                        HouseholdsLeft = new SortedDictionary<string, double>(plan.HouseholdsLeave, StringComparer.Ordinal),
                    };
            }

            // From now on the mod sees the real city.
            Storage.WriteEstimate(Estimate(figures, settings));
            Storage.WriteClock(next);
            return plan;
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
            var settings = Checked(region.Parameters);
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
                .Select(c => c.ToSnapshot(published[c.CityId], published[c.CityId].Seq, clock.Day, settings)));

            var state = new RegionState(region, snapshots, PeopleTraffic(clock, settings));
            var signals = SignalPlanner.Step(Storage.ReadSignals(), state, _engine);
            CitySignal? Signal(string city, string good) => signals.Signals.FirstOrDefault(s => s.CityId == city && s.ResourceId == good);

            // The loaded city: its import price follows the region's, within MaxPriceChange of the game's own and never
            // below the good's fixed price (V-17), if switched on. The region's selling price is only reported (the
            // signals): the game's export price is fixed (V-36 false).
            foreach (var good in settings.Goods)
            {
                var s = Signal(game.CityId, good.Id);
                game.SetImportPrice(good.Id, settings.Effects.ImportPrices && s?.Buy.Applied is double buy
                    ? ImportEffect(buy, game.DefaultImportPrice(good.Id), LandedCostEngine.ExportPriceOf(good), settings.Effects.MaxPriceChange) : null);
            }

            var next = clock.Copy();
            var byId = closed.ToDictionary(c => c.CityId, StringComparer.Ordinal);
            SettleMoves(next, live, region, byId);
            var movedOut = CarryOutCatchUp(next, game);

            // The closed cities move on in the mod's estimates.
            foreach (var city in closed)
                GoodsDynamics.Step(city, settings, g => Signal(city.CityId, g)?.Buy.Applied, g => Signal(city.CityId, g)?.Sell.Applied,
                                   g => Sellable(_engine, state, city, g));
            var commuters = new SortedDictionary<string, double>(StringComparer.Ordinal);
            var visitors = new SortedDictionary<string, double>(StringComparer.Ordinal);
            // Office demand counts what the region's cities buy from a city (step 9d): the traffic of the day's prices.
            var traffic = _engine.Traffic(state);
            // Step 9e: the loaded city's residents' trips out, as the game made them (read only, V-42), are credited to the
            // closed cities they can reach. The mod never adds visitors to the loaded city: its tourists are the game's own.
            PeopleDynamics.Step(closed, region, (c, g) => traffic.SalesOf(c, g), commuters, visitors, TripsOutOf(live, settings));

            CommuteAndOffer(next, game, live, region, byId, commuters);
            next.CommuterLoads = new SortedDictionary<string, double>(
                commuters.ToDictionary(kv => kv.Key, kv => kv.Value * settings.People.CommuterLoad), StringComparer.Ordinal);
            next.VisitorTrips = visitors;
            // People the mod moved out today were counted in the region while the city was closed: take them off the
            // baseline, so tomorrow's change holds only the moves the game made.
            next.LoadedPopulation = Populations(live);
            foreach (var kv in movedOut)
                if (next.LoadedPopulation.ContainsKey(kv.Key)) next.LoadedPopulation[kv.Key] -= kv.Value;
            next.Day = clock.Day + 1;

            Storage.WriteSignals(signals);
            foreach (var city in closed) Storage.WriteEstimate(city);
            Storage.WriteClock(next);
            return signals;
        }

        /// <summary>The loaded city has been saved: publish its figures, and the mod's estimate of it starts from them.</summary>
        public void OnCitySaved(IGameCity game)
        {
            var clock = Clock;
            var region = Storage.ReadRegion();
            var figures = game.ReadFigures();
            var previous = Storage.ReadCities().Single(s => s.CityId == game.CityId);
            Storage.WriteCity(WithIdentity(figures, previous.Seq + 1, clock.Day));
            Storage.WriteEstimate(Estimate(figures, region.Parameters));

            // Settle the moves since this morning now, so none are lost if the city is closed next.
            var closed = region.Cities.Where(c => c.CityId != game.CityId).Select(c => Storage.ReadEstimate(c.CityId))
                .Where(c => c != null).Select(c => c!).ToDictionary(c => c.CityId, StringComparer.Ordinal);
            var next = clock.Copy();
            SettleMoves(next, figures, region, closed);
            next.LoadedPopulation = Populations(figures);
            foreach (var city in closed.Values) Storage.WriteEstimate(city);
            Storage.WriteClock(next);
        }

        /// <summary>The loaded city has been closed. If it was not saved, what was played never happened as far as the
        /// region knows: the estimate goes back to its last published figures. (Known limit: people who moved in from
        /// other cities during unsaved play are not given back to them.)</summary>
        public void OnCityClosed(IGameCity game, bool saved)
        {
            var clock = Clock;
            if (!saved)
            {
                var published = Storage.ReadCities().Single(s => s.CityId == game.CityId);
                Storage.WriteEstimate(Estimate(published, Storage.ReadRegion().Parameters));
            }
            var next = clock.Copy();
            next.Loaded = null;
            next.LoadedPopulation.Clear();
            next.MigrantOffers.Clear();
            // Catch-up not finished: newcomers still owed, companies and households not yet moved, wait for the next load.
            if (next.OwedIn.Values.Any(v => v > 1e-9) || next.Progress != null)
                if (!next.Outstanding.ContainsKey(game.CityId)) next.Outstanding[game.CityId] = new CatchUpGap();
            foreach (var kv in next.OwedIn.Where(kv => kv.Value > 1e-9))
            {
                var gap = next.Outstanding[game.CityId];
                gap.People[kv.Key] = (gap.People.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
            }
            next.OwedIn.Clear();
            if (next.Progress != null)
            {
                // Closed before the catch-up finished: what was not done is left for the next load.
                if (!next.Outstanding.TryGetValue(game.CityId, out var gap)) next.Outstanding[game.CityId] = gap = new CatchUpGap();
                foreach (var kv in next.Progress.CompaniesLeft) gap.Companies[kv.Key] = (gap.Companies.TryGetValue(kv.Key, out var v) ? v : 0) - kv.Value;
                foreach (var kv in next.Progress.HouseholdsLeft) gap.People[kv.Key] = (gap.People.TryGetValue(kv.Key, out var v) ? v : 0) - kv.Value;
                next.Progress = null;
            }
            Storage.WriteClock(next);
        }

        /// <summary>
        /// Step 9f: a city joins a region in progress (a new save, or an existing city brought in), with its links and world
        /// connections. It joins as it reports itself (its people come into the region with it; they are not migrants),
        /// published as of today; the mod's estimate of it starts from its figures (default populations if it reports
        /// none, as at the start of a region), and it has nothing to catch up on. Refused, with nothing written, if the
        /// id is taken or the region would not be valid (a link to an unknown city, for example). Any time, also while
        /// another city is loaded: from the next day the loaded city trades with it.
        /// </summary>
        public void AddCity(CityEntry entry, CitySnapshot figures, IEnumerable<LinkEntry>? links = null, IEnumerable<WorldGateway>? gateways = null)
        {
            var region = Storage.ReadRegion();
            var settings = Checked(region.Parameters);
            if (string.IsNullOrEmpty(entry.CityId)) throw new ArgumentException("a city needs an id");
            if (region.Cities.Any(c => c.CityId == entry.CityId)) throw new ArgumentException($"city '{entry.CityId}' is already in the region");
            if (figures.CityId != entry.CityId) throw new ArgumentException($"the figures are for '{figures.CityId}', not '{entry.CityId}'");
            // A new manifest: the stored one (which in memory is the live object) changes only once everything checks out.
            region = new RegionManifest
            {
                Version = region.Version, RegionId = region.RegionId, Parameters = region.Parameters,
                Cities = region.Cities.Append(entry).ToList(),
                Links = region.Links.Concat(links ?? Enumerable.Empty<LinkEntry>()).ToList(),
                WorldGateways = region.WorldGateways.Concat(gateways ?? Enumerable.Empty<WorldGateway>()).ToList(),
            };
            var published = WithIdentity(figures, Math.Max(1, figures.Seq), Clock.Day);
            var problems = RegionStateValidator.Validate(new RegionState(region, Storage.ReadCities().Append(published)));
            if (problems.Count > 0) throw new RegionStateException(problems);
            Storage.WriteRegion(region);
            Storage.WriteCity(published);
            Storage.WriteEstimate(Estimate(published, settings));
        }

        /// <summary>
        /// Step 9f: a city leaves a region in progress, with its links and world connections. Not the loaded city (close it
        /// first). Its people leave the region with it (they are not emigrants). What the clock still holds for it (catch-up
        /// left over, migrants it offered, commuters and visitors on its links) and its prices go too; the other cities
        /// lose its trade from the next day. Its published figures and the mod's estimate are deleted; its save, in the
        /// game, is the player's and is never touched.
        /// </summary>
        public void RemoveCity(string cityId)
        {
            var clock = Clock;
            if (clock.Loaded == cityId) throw new InvalidOperationException($"{cityId} is loaded; close it first");
            var region = Storage.ReadRegion();
            if (region.Cities.All(c => c.CityId != cityId)) throw new ArgumentException($"city '{cityId}' is not in the region");
            var links = new HashSet<string>(region.Links.Where(l => l.A.CityId == cityId || l.B.CityId == cityId).Select(l => l.LinkId), StringComparer.Ordinal);
            region = new RegionManifest
            {
                Version = region.Version, RegionId = region.RegionId, Parameters = region.Parameters,
                Cities = region.Cities.Where(c => c.CityId != cityId).ToList(),
                Links = region.Links.Where(l => !links.Contains(l.LinkId)).ToList(),
                WorldGateways = region.WorldGateways.Where(g => g.CityId != cityId).ToList(),
            };

            var next = clock.Copy();
            next.Outstanding.Remove(cityId);
            foreach (var key in next.MigrantOffers.Keys.Where(k => k.StartsWith(cityId + "/", StringComparison.Ordinal)).ToList()) next.MigrantOffers.Remove(key);
            foreach (var id in links) { next.CommuterLoads.Remove(id); next.VisitorTrips.Remove(id); }
            var signals = Storage.ReadSignals();

            Storage.DeleteCity(cityId);
            Storage.WriteRegion(region);
            if (signals != null)
            {
                signals.Signals.RemoveAll(s => s.CityId == cityId);
                Storage.WriteSignals(signals);
            }
            Storage.WriteClock(next);
        }

        /// <summary>One day's share of the catch-up: whole companies leave, households move out. Returns the people
        /// moved out, by group.</summary>
        private static Dictionary<string, double> CarryOutCatchUp(RegionClock clock, IGameCity game)
        {
            var movedOut = new Dictionary<string, double>(StringComparer.Ordinal);
            var p = clock.Progress;
            if (p == null || p.CityId != game.CityId || p.DaysLeft <= 0) { clock.Progress = null; return movedOut; }
            foreach (var industry in p.CompaniesLeft.Keys.ToList())
            {
                var n = (int)Math.Ceiling(p.CompaniesLeft[industry] / (double)p.DaysLeft);
                if (n > 0) game.RemoveCompanies(industry, n);
                p.CompaniesLeft[industry] -= n;
                if (p.CompaniesLeft[industry] <= 0) p.CompaniesLeft.Remove(industry);
            }
            foreach (var group in p.HouseholdsLeft.Keys.ToList())
            {
                var n = p.HouseholdsLeft[group] / p.DaysLeft;
                if (n > 0)
                {
                    game.MoveOutHouseholds(group, n);
                    movedOut[group] = n;
                }
                p.HouseholdsLeft[group] -= n;
                if (p.HouseholdsLeft[group] <= 1e-9) p.HouseholdsLeft.Remove(group);
            }
            p.DaysLeft--;
            if (p.DaysLeft <= 0 || (p.CompaniesLeft.Count == 0 && p.HouseholdsLeft.Count == 0)) clock.Progress = null;
            return movedOut;
        }

        /// <summary>Traffic on links that is not goods, in goods per day by link id: yesterday's commuters (already in
        /// goods-per-day equivalents) and visitors (step 9e) x VisitRule.TripLoad.</summary>
        public static SortedDictionary<string, double> PeopleTraffic(RegionClock clock, ModelParameters settings)
        {
            var load = new SortedDictionary<string, double>(clock.CommuterLoads, StringComparer.Ordinal);
            var perVisitor = Math.Max(0, settings.Visits?.TripLoad ?? 0);
            foreach (var kv in clock.VisitorTrips)
                load[kv.Key] = (load.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value * perVisitor;
            return load;
        }

        /// <summary>The loaded city's residents' trips out, from its figures (step 9e, V-42 read only); none when not reported.</summary>
        private static IReadOnlyList<TripsOut> TripsOutOf(CitySnapshot live, ModelParameters settings) => live.Visits == null
            ? Array.Empty<TripsOut>()
            : new[] { new TripsOut
            {
                FromCityId = live.CityId, DayTrips = live.Visits.DayTripsOut ?? 0, OvernightStays = live.Visits.OvernightStaysOut ?? 0,
                // Its shops' capacity for the visit good, as for closed cities (PeopleDynamics.Attraction).
                HomeAttraction = live.Resources.FirstOrDefault(r => r.ResourceId == settings.Visits?.Good)?.CapacityEstimatePerGameDay ?? 0,
            } };

        private static SortedDictionary<string, double> Populations(CitySnapshot figures) =>
            new SortedDictionary<string, double>(figures.People.ToDictionary(g => g.GroupId, g => g.Population ?? 0), StringComparer.Ordinal);

        /// <summary>
        /// Who moved into or out of the loaded city since yesterday, settled against the region: arrivals are taken from the
        /// closed cities that offered migrants (in proportion to their offers), the rest came from abroad; departures go to
        /// linked closed cities with free homes, the rest leave the region.
        /// </summary>
        private static void SettleMoves(RegionClock clock, CitySnapshot live, RegionManifest region, IReadOnlyDictionary<string, CityModel> closed)
        {
            if (clock.LoadedPopulation.Count == 0 || clock.Loaded == null) return;
            var linked = LinkedClosed(region, clock.Loaded, closed);
            foreach (var g in live.People)
            {
                if (!clock.LoadedPopulation.TryGetValue(g.GroupId, out var yesterday)) continue;
                var change = (g.Population ?? 0) - yesterday;
                // Catch-up moves were already counted in the region when the city was estimated; count them only once.
                if (change > 1e-9 && clock.OwedIn.TryGetValue(g.GroupId, out var owedIn) && owedIn > 0)
                {
                    var n = Math.Min(change, owedIn);
                    clock.OwedIn[g.GroupId] = owedIn - n;
                    change -= n;
                }
                if (change > 1e-9)
                {
                    var offers = clock.MigrantOffers.Where(o => o.Key.EndsWith("/" + g.GroupId, StringComparison.Ordinal) && o.Value > 0)
                        .Select(o => (City: o.Key.Substring(0, o.Key.Length - g.GroupId.Length - 1), Offer: o.Value))
                        .Where(o => closed.ContainsKey(o.City)).ToList();
                    var offered = offers.Sum(o => o.Offer);
                    var taken = Math.Min(change, offered);
                    foreach (var (city, offer) in offers)
                    {
                        if (!closed[city].People.TryGetValue(g.GroupId, out var group)) continue;
                        var n = Math.Min(group.Population, taken * offer / offered);
                        group.Population -= n;
                        group.Unemployed = Math.Max(0, group.Unemployed - n);
                        closed[city].InternalDepartures += n;
                        // As between closed cities: the movers were unemployed; the city services of their homes stay.
                    }
                    clock.PeopleFromAbroad += change - taken;
                }
                else if (change < -1e-9)
                {
                    var leaving = -change;
                    foreach (var city in linked)
                    {
                        if (leaving <= 0) break;
                        if (!city.People.TryGetValue(g.GroupId, out var group)) continue;
                        var n = Math.Min(leaving, city.FreeHousing());
                        if (n <= 0) continue;
                        group.Population += n;
                        group.Unemployed += n;
                        city.InternalArrivals += n;
                        leaving -= n;
                    }
                    clock.PeopleToAbroad += leaving;
                }
            }
        }

        /// <summary>
        /// Commuting between the loaded city and closed cities within commuting distance, and the migrants each linked
        /// closed city offers the loaded one for tomorrow. Sets the loaded city's commuters and immigration limit.
        /// </summary>
        private static void CommuteAndOffer(RegionClock clock, IGameCity game, CitySnapshot live, RegionManifest region,
                                            IReadOnlyDictionary<string, CityModel> closed, IDictionary<string, double> commuters)
        {
            var settings = region.Parameters;
            var r = settings.People;
            var links = region.Links.Where(l => !l.Broken
                    && ((l.A.CityId == game.CityId && closed.ContainsKey(l.B.CityId)) || (l.B.CityId == game.CityId && closed.ContainsKey(l.A.CityId))))
                .OrderBy(l => l.LinkId, StringComparer.Ordinal).ToList();
            clock.MigrantOffers.Clear();

            foreach (var g in live.People)
            {
                var population = g.Population ?? 0;
                var employed = g.Employed ?? 0;
                var vacancies = Math.Max(0, (g.Jobs ?? 0) - employed);
                var unemployed = Math.Max(0, population - employed);
                double inbound = 0, outbound = 0;

                // Commuting: unemployed workers fill open jobs across a short link, both ways. Daily, not a move.
                if (settings.Effects.Commuters)
                    foreach (var l in links.Where(l => l.DistanceKm <= r.CommuteMaxKm))
                    {
                        var other = closed[l.A.CityId == game.CityId ? l.B.CityId : l.A.CityId];
                        if (!other.People.TryGetValue(g.GroupId, out var og)) continue;
                        var i = Math.Min(og.Unemployed, vacancies - inbound);
                        var o = Math.Min(unemployed - outbound, og.Vacancies);
                        if (i > 0) { og.Unemployed -= i; og.Employed += i; other.CommutersOut += i; inbound += i; }
                        if (o > 0) { og.Vacancies -= o; og.CommutersIn += o; other.CommutersIn += o; outbound += o; }
                        if (i > 0 || o > 0) commuters[l.LinkId] = (commuters.TryGetValue(l.LinkId, out var c) ? c : 0) + Math.Max(0, i) + Math.Max(0, o);
                    }
                game.SetCommuters(g.GroupId, inbound, outbound);

                // Migrants on offer: people in a linked closed city with higher unemployment than the loaded city's.
                var loadedRate = population > 0 ? Math.Max(0, unemployed - outbound) / population : 0;
                double offered = 0;
                foreach (var l in links)
                {
                    var other = closed[l.A.CityId == game.CityId ? l.B.CityId : l.A.CityId];
                    if (!other.People.TryGetValue(g.GroupId, out var og) || og.Population <= 0) continue;
                    var rate = og.Unemployed / og.Population;
                    var gap = rate - loadedRate - r.MigrationMinGap;
                    if (gap <= 0) continue;
                    var key = other.CityId + "/" + g.GroupId;
                    var already = clock.MigrantOffers.TryGetValue(key, out var a) ? a : 0;
                    // At most MaxDepartureShare of the group a day, as for moves between closed cities.
                    var n = Math.Min(Math.Min(r.MigrationRate * gap * og.Population, Math.Min(r.MaxMigrationShare, r.MaxDepartureShare) * og.Population),
                                     og.Unemployed) - already;
                    if (n <= 0) continue;
                    clock.MigrantOffers[key] = already + n;
                    offered += n;
                }
                var fromAbroad = r.ImmigrationRate * Math.Max(0, vacancies - inbound);
                var owed = clock.OwedIn.TryGetValue(g.GroupId, out var owedIn) ? owedIn : 0;
                game.SetImmigrationLimit(g.GroupId, settings.Effects.ImmigrationLimit ? offered + fromAbroad + owed : (double?)null);
            }
        }

        private static List<CityModel> LinkedClosed(RegionManifest region, string loaded, IReadOnlyDictionary<string, CityModel> closed) =>
            region.Links.Where(l => !l.Broken && (l.A.CityId == loaded || l.B.CityId == loaded))
                .OrderBy(l => l.LinkId, StringComparer.Ordinal)
                .Select(l => l.A.CityId == loaded ? l.B.CityId : l.A.CityId)
                .Distinct().Where(closed.ContainsKey).Select(id => closed[id]).ToList();

        /// <summary>Most of a good a city can sell per day: its own use plus what the region buys from it (and a little
        /// headroom), when it has no way to export; null (no limit) when it can reach a world connection. The world
        /// always buys (step 9c): a producer with an export route sells its unsold surplus at the good's fixed export
        /// price (SignalPlanner), even when that is below its usual price, and then makes less through its margin instead
        /// of being capped here.</summary>
        public static double? Sellable(LandedCostEngine engine, RegionState state, CityModel city, string good)
        {
            if (state.Snapshots.All(s => s.CityId != city.CityId) || state.Good(good) == null) return null;
            if (engine.WorldExportPrice(state, city.CityId, good) != null) return null;
            return (city.Use(good) + engine.Traffic(state).SalesOf(city.CityId, good)) * (1 + state.Manifest.Parameters.Economy.SalesHeadroom);
        }

        /// <summary>The import price the mod sets: the region's price, kept within MaxPriceChange of the game's own either
        /// way and never below the good's fixed price (V-17: the trade cost on top of it cannot be negative); null (nothing
        /// set, the game's own price stands) when that comes to the game's own price.</summary>
        public static double? ImportEffect(double regionPrice, double gamePrice, double fixedPrice, double maxChange)
        {
            var change = Math.Max(0, maxChange);
            var floor = Math.Min(gamePrice, Math.Max(fixedPrice, gamePrice * (1 - change)));
            var price = Math.Max(floor, Math.Min(gamePrice * (1 + change), regionPrice));
            return Math.Abs(price - gamePrice) < 1e-9 ? (double?)null : price;
        }

        private static CitySnapshot WithIdentity(CitySnapshot figures, int seq, double? day) => new CitySnapshot
        {
            Version = figures.Version, CityId = figures.CityId, Seq = seq, GameDays = day,
            Resources = figures.Resources, OutsideConnections = figures.OutsideConnections, People = figures.People, Housing = figures.Housing,
            ZonedHomes = figures.ZonedHomes, ZonedLand = figures.ZonedLand, Demand = figures.Demand, Visits = figures.Visits,
        };
    }
}
