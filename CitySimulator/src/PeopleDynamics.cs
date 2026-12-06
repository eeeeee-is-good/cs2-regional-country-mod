using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Simulator
{
    /// <summary>
    /// People, jobs, homes and businesses, run once per period after goods react (settings: People, Economy, and the
    /// industries' JobsPerUnit):
    ///   jobs from output -> employment -> commuting over short links -> migration along links toward lower
    ///   unemployment, capped by free homes -> arrivals from and departures abroad -> companies open and close
    ///   -> household spending follows employment.
    /// Frozen (closed) cities take no part: nobody moves into or out of them.
    /// Deliberately not forced to balance: lags and caps leave normal unemployment, vacancies and shortages.
    /// </summary>
    public static class PeopleDynamics
    {
        /// <summary>Gives every city a population: the groups' default populations, or <paramref name="population"/> by
        /// group id.</summary>
        public static void Attach(RegionSimulation sim, IReadOnlyDictionary<string, double>? population = null)
        {
            foreach (var city in sim.Cities.Values) Attach(city, sim.Settings, population);
        }

        /// <summary>Gives one city a population, homes, the jobs not tied to its industries, and room for new companies.</summary>
        public static void Attach(CityModel city, ModelParameters settings, IReadOnlyDictionary<string, double>? population = null)
        {
            {
                foreach (var group in settings.PeopleGroups)
                    city.People[group.Id] = new GroupState
                    {
                        GroupId = group.Id,
                        Population = population != null && population.TryGetValue(group.Id, out var n) ? n : group.DefaultPopulation,
                    };
                city.Housing = city.TotalPopulation() * settings.People.InitialHousingRatio;
                foreach (var g in city.People.Values)
                    g.OtherJobs = Math.Max(0, g.Population * settings.People.InitialEmploymentRate - IndustryJobs(city, settings, g.GroupId));
                foreach (var ind in city.Industries.Values) ind.Space = ind.Companies * settings.Economy.InitialSpaceRatio;
                Employment(city, settings);
                city.InitialSpending = Spending(city, settings);
            }
        }

        private static double JobsPerUnit(ModelParameters settings, string industryId, string group) =>
            settings.Industries.FirstOrDefault(i => i.Id == industryId)?.JobsPerUnit.TryGetValue(group, out var j) == true ? j : 0;

        private static double IndustryJobs(CityModel city, ModelParameters settings, string group) =>
            city.Industries.Values.Sum(i => i.Output * JobsPerUnit(settings, i.IndustryId, group));

        private static double Spending(CityModel c, ModelParameters settings) =>
            c.People.Values.Sum(g => g.Employed + settings.People.UnemployedSpending * g.Unemployed);

        private static void Employment(CityModel c, ModelParameters settings)
        {
            foreach (var g in c.People.Values)
            {
                g.Jobs = g.OtherJobs + IndustryJobs(c, settings, g.GroupId);
                g.Employed = Math.Min(g.Population, g.Jobs);
                g.Unemployed = g.Population - g.Employed;
                g.Vacancies = g.Jobs - g.Employed;
            }
            c.CommutersIn = c.CommutersOut = 0;
        }

        internal static void Step(RegionSimulation sim, ISet<string> active) =>
            Step(sim.Cities.Values.Where(c => active.Contains(c.CityId)).ToList(), sim.Scenario.Manifest, (c, g) => sim.Signal(c, g)?.Sell.Applied);

        /// <param name="cities">The cities taking part, sorted by id; cities without people are skipped.</param>
        /// <param name="sellPrice">Applied selling price of (city, good), or null.</param>
        public static void Step(IReadOnlyList<CityModel> cities, RegionManifest manifest, Func<string, string, double?> sellPrice)
        {
            var settings = manifest.Parameters;
            var r = settings.People;
            cities = cities.Where(c => c.People.Count > 0).OrderBy(c => c.CityId, StringComparer.Ordinal).ToList();
            var byId = cities.ToDictionary(c => c.CityId, StringComparer.Ordinal);
            var groups = settings.PeopleGroups.Select(g => g.Id).ToList();

            // 1. Jobs and local employment.
            foreach (var c in cities) Employment(c, settings);

            // Usable direct links between active cities, in link-id order (deterministic).
            var links = manifest.Links
                .Where(l => !l.Broken && byId.ContainsKey(l.A.CityId) && byId.ContainsKey(l.B.CityId))
                .OrderBy(l => l.LinkId, StringComparer.Ordinal).ToList();

            // 2. Commuting: unemployed workers fill vacancies in a linked city within commuting distance. Daily, not a move.
            foreach (var l in links.Where(l => l.DistanceKm <= r.CommuteMaxKm))
                foreach (var (from, to) in new[] { (l.A.CityId, l.B.CityId), (l.B.CityId, l.A.CityId) })
                    foreach (var g in groups)
                    {
                        var a = byId[from]; var b = byId[to];
                        if (!a.People.TryGetValue(g, out var ga) || !b.People.TryGetValue(g, out var gb)) continue;
                        var n = Math.Min(ga.Unemployed, gb.Vacancies);
                        if (n <= 0) continue;
                        ga.Unemployed -= n; ga.Employed += n; gb.Vacancies -= n;
                        a.CommutersOut += n; b.CommutersIn += n;
                    }

            // 3. Migration toward lower unemployment along any link, capped by free homes at the destination.
            foreach (var l in links)
                foreach (var (from, to) in new[] { (l.A.CityId, l.B.CityId), (l.B.CityId, l.A.CityId) })
                    foreach (var g in groups)
                    {
                        var a = byId[from]; var b = byId[to];
                        if (!a.People.TryGetValue(g, out var ga) || !b.People.TryGetValue(g, out var gb) || ga.Population <= 0) continue;
                        var ua = ga.Unemployed / ga.Population;
                        var ub = gb.Population > 0 ? gb.Unemployed / gb.Population : 0;
                        if (ua <= ub) continue;
                        var n = Math.Min(Math.Min(r.MigrationRate * (ua - ub) * ga.Population, r.MaxMigrationShare * ga.Population),
                                         Math.Min(ga.Unemployed, b.FreeHousing()));
                        if (n <= 0) continue;
                        ga.Population -= n; ga.Unemployed -= n; a.InternalDepartures += n;
                        gb.Population += n; b.InternalArrivals += n;
                        // A newcomer takes a vacancy if there is one, otherwise is unemployed there.
                        var hired = Math.Min(n, gb.Vacancies);
                        gb.Employed += hired; gb.Vacancies -= hired; gb.Unemployed += n - hired;
                    }

            // 4. Abroad: arrivals fill remaining vacancies where homes are free; high unemployment sends people away.
            foreach (var c in cities)
                foreach (var g in c.People.Values)
                {
                    var arrive = Math.Min(r.ImmigrationRate * g.Vacancies, c.FreeHousing());
                    if (arrive > 0)
                    {
                        g.Population += arrive; g.Employed += arrive; g.Vacancies -= arrive; c.InternationalArrivals += arrive;
                    }
                    if (g.Population > 0 && g.Unemployed / g.Population > r.EmigrationThreshold)
                    {
                        var leave = r.EmigrationRate * g.Unemployed;
                        g.Population -= leave; g.Unemployed -= leave; c.InternationalDepartures += leave;
                    }
                }

            // 5. Companies open and close, and 6. spending feeds household use.
            var e = settings.Economy;
            foreach (var c in cities)
            {
                foreach (var ind in c.Industries.Values)
                {
                    var basePrice = settings.Goods.FirstOrDefault(x => x.Id == ind.Good)?.ProducerPrice ?? 0;
                    var sell = sellPrice(c.CityId, ind.Good);
                    if (ind.Capacity <= 0 || basePrice <= 0) continue;
                    var utilisation = ind.Output / ind.Capacity;
                    if (sell is double s && (s - basePrice) / basePrice > e.EntryPremium && utilisation >= e.EntryUtilisation)
                    {
                        // New companies need free industrial buildings and idle local workers to staff them.
                        var workersPerCompany = groups.Sum(g => JobsPerUnit(settings, ind.IndustryId, g)) * ind.CapacityPerCompany;
                        var byWorkers = workersPerCompany > 0 ? c.People.Values.Sum(g => g.Unemployed) / workersPerCompany : double.PositiveInfinity;
                        var add = Math.Min(Math.Min(e.CompanyGrowth * ind.Companies, byWorkers), Math.Max(0, ind.Space - ind.Companies));
                        if (add > 0)
                        {
                            // New companies come with their output: the supply curve shifts out in proportion.
                            ind.BaseOutput *= (ind.Companies + add) / ind.Companies;
                            ind.Companies += add;
                        }
                    }
                    else if (utilisation < e.ExitUtilisation)
                    {
                        // Idle companies close; production is untouched (closing idle capacity must not cut output, or
                        // output falls, utilisation falls and closures feed on themselves).
                        var cut = Math.Min(e.CompanyShrink * ind.Companies, (ind.Capacity - ind.Output) / ind.CapacityPerCompany);
                        if (cut > 0)
                        {
                            ind.Companies -= cut;
                            ind.BaseOutput = Math.Min(ind.BaseOutput, ind.Capacity);
                        }
                    }
                }
                var spending = Spending(c, settings);
                foreach (var use in c.Uses.Values)
                    use.HouseholdBaseUse = use.InitialHouseholdUse * (c.InitialSpending > 0 ? spending / c.InitialSpending : 1);
            }
        }
    }
}
