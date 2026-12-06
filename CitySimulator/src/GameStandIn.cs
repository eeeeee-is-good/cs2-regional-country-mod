using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Mod;

namespace Regions.Simulator
{
    /// <summary>
    /// SIMULATOR ONLY. Plays the loaded city the way unmodded CS2 would, as grouped numbers:
    ///   - exports fetch the good's fixed export price, as in CS2; imports cost the world price, rising with the city's
    ///     net imports of the good (settings: Game.ImportVolumeThreshold, the shape of CS2's TradeSystem);
    ///   - people arrive from outside whenever there are open jobs and free homes (settings: Game), from nowhere, unless
    ///     the mod limits them;
    ///   - businesses and households react to the prices they face, as in the mod's own city model;
    ///   - homes are built where there is housing demand, on land zoned for homes, by the same rule as closed cities;
    ///   - understaffed industries make less, as in the mod's own city model (GoodsDynamics.StaffedShare);
    ///   - companies open into free land of their own zone where that zone's demand is positive, as in CS2: industry for
    ///     local demand only, shops for residents' spending, offices for demand where graduates are free, extractors
    ///     whenever a lot is free (PeopleDynamics.BusinessesAndSpending); it reports its demand per zone (V-38);
    ///   - tourists come from abroad and residents go out on Travel trips, taking their spending with them, as the game's
    ///     own (PeopleDynamics.GameVisits, step 9e); it reports them (V-42, read only). The mod has no way to add visitors.
    /// The mod changes it only through <see cref="IGameCity"/>. Grouped numbers stand in for the real game's buildings
    /// and citizens; the point is that, with an effect off, the city behaves as if the mod were not there.
    /// </summary>
    public sealed class GameCity : IGameCity
    {
        private readonly CitySnapshot _identity;
        private readonly Func<ModelParameters> _settings;

        /// <param name="state">The city as in its save; changed in place as days are played.</param>
        /// <param name="identity">Its outside connections and which figures it reports (from its first snapshot).</param>
        /// <param name="settings">The region's settings now (prices and rules can change during play).</param>
        public GameCity(CityModel state, CitySnapshot identity, Func<ModelParameters> settings)
        {
            State = state;
            _identity = identity;
            _settings = settings;
        }

        public CityModel State { get; }
        public string CityId => State.CityId;
        /// <summary>Prices the mod has set, by good. Missing = the game's own price.</summary>
        public SortedDictionary<string, double> ImportPrices { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Most people of a group who may move in today, as the mod set it. Missing = no limit (unmodded).</summary>
        public SortedDictionary<string, double> ImmigrationLimits { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Workers of a group coming in from other cities today, and going out to them.</summary>
        public SortedDictionary<string, (double Inbound, double Outbound)> Commuters { get; } = new SortedDictionary<string, (double, double)>(StringComparer.Ordinal);

        /// <summary>The game knows its own companies, so it always reports them.</summary>
        public CitySnapshot ReadFigures()
        {
            var figures = State.ToSnapshot(_identity, 0, null, _settings());
            foreach (var r in figures.Resources)
                if (State.Industries.Values.Any(i => i.Good == r.ResourceId))
                    r.ProducerCompanyCount = (int)Math.Round(State.Companies(r.ResourceId));
            return figures;
        }

        /// <summary>
        /// The game's own import price: the export (fixed) price plus a trade cost, the part of the world price above it,
        /// which grows with the square root of the city's net imports of the good beyond Game.ImportVolumeThreshold a day.
        /// An approximation of CS2's TradeSystem (1.7.0f1), which multiplies the distance cost by max(50, sqrt(net
        /// imports)) per good and mode for the whole city; here per good, over all modes.
        /// </summary>
        public double DefaultImportPrice(string good)
        {
            if (Good(good) is not GoodDefinition g) return 0;
            var fixedPrice = Regions.Engine.LandedCostEngine.ExportPriceOf(g);
            var netImports = Math.Max(0, State.Use(good) - State.Output(good));
            var threshold = _settings().Game.ImportVolumeThreshold;
            var factor = threshold > 0 ? Math.Max(1, Math.Sqrt(netImports / threshold)) : 1;
            return fixedPrice + Math.Max(0, g.WorldPrice - fixedPrice) * factor;
        }

        public void SetImportPrice(string good, double? price) => Set(ImportPrices, good, price);
        public void SetImmigrationLimit(string group, double? peoplePerDay) => Set(ImmigrationLimits, group, peoplePerDay);
        public void SetCommuters(string group, double inbound, double outbound) => Commuters[group] = (Math.Max(0, inbound), Math.Max(0, outbound));

        /// <summary>Whole companies leave; their output goes with them; their buildings stay, empty (zoned land is unchanged).</summary>
        public void RemoveCompanies(string industryId, int count)
        {
            if (!State.Industries.TryGetValue(industryId, out var ind) || ind.Companies <= 0) return;
            var n = Math.Min(count, Math.Floor(ind.Companies + 1e-9));
            if (n <= 0) return;
            var keep = (ind.Companies - n) / ind.Companies;
            ind.Companies -= n;
            ind.Output *= keep;
            ind.BaseOutput *= keep;
            CompaniesRemoved += n;
        }

        /// <summary>People move out, the unemployed first; their homes stay, empty (Housing is unchanged).</summary>
        public void MoveOutHouseholds(string group, double people)
        {
            if (!State.People.TryGetValue(group, out var g)) return;
            var n = Math.Min(Math.Max(0, people), g.Population);
            var jobless = Math.Min(n, g.Unemployed);
            g.Population -= n;
            g.Unemployed -= jobless;
            g.Employed -= n - jobless;
            g.Vacancies += n - jobless;
            State.InternationalDepartures += n;
            HouseholdsMovedOut += n;
        }

        public void RaiseDemand(string industryId, double targetCompanies, int days) =>
            State.RaisedDemand[industryId] = new RaisedDemand { TargetCompanies = targetCompanies, DaysLeft = days };

        /// <summary>Totals of what the mod made happen here, for tests and the panel.</summary>
        public double CompaniesRemoved { get; private set; }
        public double HouseholdsMovedOut { get; private set; }

        /// <summary>What the city pays for imports of a good today.</summary>
        public double ImportPrice(string good) => ImportPrices.TryGetValue(good, out var p) ? p : DefaultImportPrice(good);
        /// <summary>What the city's exports of a good fetch: the good's fixed export price, always (the mod cannot change it).</summary>
        public double ExportPrice(string good) => Good(good) is GoodDefinition g ? Regions.Engine.LandedCostEngine.ExportPriceOf(g) : 0;

        /// <summary>The game simulates one day.</summary>
        public void AdvanceDay()
        {
            var settings = _settings();
            GoodsDynamics.Step(State, settings, g => ImportPrice(g), g => ExportPrice(g));
            if (State.People.Count == 0) return;
            PeopleDynamics.Employment(State, settings);
            // Commuters from other cities fill open jobs; the city's unemployed find work in other cities.
            foreach (var g in State.People.Values)
            {
                if (!Commuters.TryGetValue(g.GroupId, out var c)) continue;
                var inbound = Math.Min(c.Inbound, g.Vacancies);
                var outbound = Math.Min(c.Outbound, g.Unemployed);
                g.Vacancies -= inbound; g.CommutersIn += inbound; State.CommutersIn += inbound;
                g.Unemployed -= outbound; g.Employed += outbound; State.CommutersOut += outbound;
            }
            // Unmodded, people arrive from outside whenever there are jobs and homes; the mod may limit how many.
            // Unmodded departures are not capped: the game decides them.
            PeopleDynamics.Abroad(State, settings.Game.ImmigrationRate, settings.Game.EmigrationThreshold, settings.Game.EmigrationRate,
                                  g => ImmigrationLimits.TryGetValue(g, out var most) ? most : (double?)null);
            // Where jobs are open and homes are short, homes are built on zoned land.
            PeopleDynamics.BuildHomes(State, settings.People);
            // The game's own tourists come, and its residents go out on Travel trips (V-42); the mod adds no visitors here.
            PeopleDynamics.GameVisits(State, settings);
            // The game knows only its own city: its demand is local (no region's purchases).
            PeopleDynamics.BusinessesAndSpending(State, settings);
            GrowWithRaisedDemand(settings);
        }

        /// <summary>Raised demand makes the game open companies toward the target, where there is room and staff.</summary>
        private void GrowWithRaisedDemand(ModelParameters settings)
        {
            foreach (var id in State.RaisedDemand.Keys.ToList())
            {
                var demand = State.RaisedDemand[id];
                if (State.Industries.TryGetValue(id, out var ind) && ind.Companies < demand.TargetCompanies)
                {
                    var groups = settings.PeopleGroups.Select(g => g.Id).ToList();
                    var workersPerCompany = groups.Sum(g => PeopleDynamics.JobsPerUnit(settings, id, g)) * ind.CapacityPerCompany;
                    var byWorkers = workersPerCompany > 0 ? State.People.Values.Sum(g => g.Unemployed) / workersPerCompany : double.PositiveInfinity;
                    var room = State.FreeLand(CityModel.ZoneOf(settings, id), settings);
                    var add = Math.Min(Math.Min(settings.Economy.CompanyGrowth * Math.Max(1, ind.Companies), demand.TargetCompanies - ind.Companies),
                                       Math.Min(room, byWorkers));
                    if (add > 0)
                    {
                        if (ind.Companies > 0) ind.BaseOutput *= (ind.Companies + add) / ind.Companies;
                        ind.Companies += add;
                    }
                }
                demand.DaysLeft--;
                if (demand.DaysLeft <= 0) State.RaisedDemand.Remove(id);
            }
        }

        private GoodDefinition? Good(string id) => _settings().Goods.FirstOrDefault(g => g.Id == id);

        private static void Set(SortedDictionary<string, double> prices, string good, double? price)
        {
            if (price is double p) prices[good] = p;
            else prices.Remove(good);
        }
    }
}
