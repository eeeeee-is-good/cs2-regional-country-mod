using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Mod;

namespace Regions.Simulator
{
    /// <summary>
    /// SIMULATOR ONLY. Plays the loaded city the way unmodded CS2 would, as grouped numbers:
    ///   - imports cost the world price, exports fetch the producer price (no region, no freight);
    ///   - people arrive from outside whenever there are open jobs and free homes (settings: Game), from nowhere, unless
    ///     the mod limits them;
    ///   - businesses and households react to the prices they face, as in the mod's own city model;
    ///   - homes are built where there is housing demand, on land zoned for homes, by the same rule as closed cities;
    ///   - understaffed industries make less, as in the mod's own city model (GoodsDynamics.StaffedShare).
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
        public SortedDictionary<string, double> ExportPrices { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Most people of a group who may move in today, as the mod set it. Missing = no limit (unmodded).</summary>
        public SortedDictionary<string, double> ImmigrationLimits { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Workers of a group coming in from other cities today, and going out to them.</summary>
        public SortedDictionary<string, (double Inbound, double Outbound)> Commuters { get; } = new SortedDictionary<string, (double, double)>(StringComparer.Ordinal);

        /// <summary>The game knows its own companies, so it always reports them.</summary>
        public CitySnapshot ReadFigures()
        {
            var figures = State.ToSnapshot(_identity, 0, null);
            foreach (var r in figures.Resources)
                if (State.Industries.Values.Any(i => i.Good == r.ResourceId))
                    r.ProducerCompanyCount = (int)Math.Round(State.Companies(r.ResourceId));
            return figures;
        }

        public double DefaultImportPrice(string good) => Good(good)?.WorldPrice ?? 0;
        public double DefaultExportPrice(string good) => Good(good)?.ProducerPrice ?? 0;

        public void SetImportPrice(string good, double? price) => Set(ImportPrices, good, price);
        public void SetExportPrice(string good, double? price) => Set(ExportPrices, good, price);
        public void SetImmigrationLimit(string group, double? peoplePerDay) => Set(ImmigrationLimits, group, peoplePerDay);
        public void SetCommuters(string group, double inbound, double outbound) => Commuters[group] = (Math.Max(0, inbound), Math.Max(0, outbound));

        /// <summary>Whole companies leave; their output goes with them; their buildings stay, empty (Space is unchanged).</summary>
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
        /// <summary>What the city's exports of a good fetch today.</summary>
        public double ExportPrice(string good) => ExportPrices.TryGetValue(good, out var p) ? p : DefaultExportPrice(good);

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
                                  settings.People, g => ImmigrationLimits.TryGetValue(g, out var most) ? most : (double?)null);
            // Where jobs are open and homes are short, homes are built on zoned land.
            PeopleDynamics.BuildHomes(State, settings.People);
            PeopleDynamics.BusinessesAndSpending(State, settings, g => ExportPrice(g));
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
                    var add = Math.Min(Math.Min(settings.Economy.CompanyGrowth * Math.Max(1, ind.Companies), demand.TargetCompanies - ind.Companies),
                                       Math.Min(Math.Max(0, ind.Space - ind.Companies), byWorkers));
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
