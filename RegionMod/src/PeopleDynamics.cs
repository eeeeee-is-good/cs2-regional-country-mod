using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
{
    /// <summary>
    /// People, jobs, homes and businesses, run once per period after goods react (settings: People, Economy, and the
    /// industries' JobsPerUnit):
    ///   jobs from output, plus local jobs that follow the population -> employment -> commuting over short links
    ///   -> migration along links toward lower unemployment, capped by free homes -> arrivals from and departures
    ///   abroad (departures capped per period) -> homes built where jobs are open -> companies open and close
    ///   -> household spending follows employment.
    /// The pieces are public so the game stand-in can use the local ones (employment, businesses, spending) with its
    /// own, unmodded immigration. Deliberately not forced to balance: lags and caps leave normal unemployment.
    /// </summary>
    public static class PeopleDynamics
    {
        /// <summary>Gives one city a population, homes, local jobs (the jobs not tied to its industries), and room for new
        /// companies.</summary>
        public static void Attach(CityModel city, ModelParameters settings, IReadOnlyDictionary<string, double>? population = null)
        {
            foreach (var group in settings.PeopleGroups)
                city.People[group.Id] = new GroupState
                {
                    GroupId = group.Id,
                    Population = population != null && population.TryGetValue(group.Id, out var n) ? n : group.DefaultPopulation,
                };
            city.Housing = city.TotalPopulation() * settings.People.InitialHousingRatio;
            city.ZonedHomes = city.Housing * settings.People.ZonedHousingRatio;
            foreach (var g in city.People.Values)
                g.LocalJobsPerPerson = LocalJobsPerPerson(g.Population, IndustryJobs(city, settings, g.GroupId), null, settings.People);
            foreach (var ind in city.Industries.Values) ind.Space = ind.Companies * settings.Economy.InitialSpaceRatio;
            Employment(city, settings);
            city.InitialSpending = Spending(city, settings);
            // Now that it has people, households buy the finished goods it reports.
            GoodsDynamics.SetUpHouseholdUse(city, settings);
        }

        /// <summary>
        /// Local jobs (shops and services) per person in one group, when a city is set up. With its jobs reported, they
        /// are the jobs its industries do not account for. Otherwise they make up InitialEmploymentRate with the
        /// industry jobs, but are never fewer than MinLocalJobShare: a city whose industry alone employs everyone still
        /// has shops and services. Below 1 per person, so growth that brings its own local jobs stays bounded.
        /// </summary>
        public static double LocalJobsPerPerson(double population, double industryJobs, double? reportedJobs, PeopleRule rule)
        {
            if (population <= 0) return rule.MinLocalJobShare;
            if (reportedJobs is double jobs) return Math.Max(0, jobs - industryJobs) / population;
            return Math.Max(rule.MinLocalJobShare, (rule.InitialEmploymentRate * population - industryJobs) / population);
        }

        public static double JobsPerUnit(ModelParameters settings, string industryId, string group) =>
            settings.Industries.FirstOrDefault(i => i.Id == industryId)?.JobsPerUnit.TryGetValue(group, out var j) == true ? j : 0;

        public static double IndustryJobs(CityModel city, ModelParameters settings, string group) =>
            city.Industries.Values.Sum(i => i.Output * JobsPerUnit(settings, i.IndustryId, group));

        public static double Spending(CityModel c, ModelParameters settings) =>
            c.People.Values.Sum(g => g.Employed + settings.People.UnemployedSpending * g.Unemployed);

        /// <summary>Jobs from today's output and the local jobs of today's population, and who in the city fills them.
        /// Resets commuting.</summary>
        public static void Employment(CityModel c, ModelParameters settings)
        {
            foreach (var g in c.People.Values)
            {
                g.OtherJobs = g.LocalJobsPerPerson * g.Population;
                g.Jobs = g.OtherJobs + IndustryJobs(c, settings, g.GroupId);
                g.Employed = Math.Min(g.Population, g.Jobs);
                g.Unemployed = g.Population - g.Employed;
                g.Vacancies = g.Jobs - g.Employed;
                g.CommutersIn = 0;
            }
            c.CommutersIn = c.CommutersOut = 0;
        }

        /// <summary>
        /// People arriving from and leaving for outside the city: arrivals fill open jobs where homes are free (at most
        /// <paramref name="limit"/> of a group, when given); high unemployment sends people away (at most
        /// <paramref name="leaveLimit"/> of a group, when given). People who leave for lack of work leave their local jobs
        /// behind (the shops and services stay, up to one job per person), so unemployment falls as they
        /// go and the outflow stops. Otherwise local jobs would shrink with the people, unemployment would never fall,
        /// and a city whose industry died would empty out.
        /// </summary>
        public static void Abroad(CityModel c, double immigrationRate, double emigrationThreshold, double emigrationRate, PeopleRule rule,
                                  Func<string, double?>? limit = null, Func<string, double?>? leaveLimit = null)
        {
            foreach (var g in c.People.Values)
            {
                var arrive = Math.Min(immigrationRate * g.Vacancies, c.FreeHousing());
                if (limit?.Invoke(g.GroupId) is double most) arrive = Math.Min(arrive, Math.Max(0, most));
                if (arrive > 0)
                {
                    g.Population += arrive; g.Employed += arrive; g.Vacancies -= arrive; c.InternationalArrivals += arrive;
                }
                if (g.Population > 0 && g.Unemployed / g.Population > emigrationThreshold)
                {
                    var leave = emigrationRate * g.Unemployed;
                    if (leaveLimit?.Invoke(g.GroupId) is double cap) leave = Math.Min(leave, Math.Max(0, cap));
                    if (leave <= 0) continue;
                    var before = g.Population;
                    g.Population -= leave; g.Unemployed -= leave; c.InternationalDepartures += leave;
                    KeepLocalJobs(g, before, rule);
                }
            }
        }

        /// <summary>A group's population fell from <paramref name="before"/> but its local jobs stay (the shops and services
        /// do not leave with the unemployed): more per person, up to one job each (never lowered). So a city that loses its
        /// unemployed, abroad or to a neighbour, runs out of people to send and the outflow stops.</summary>
        public static void KeepLocalJobs(GroupState g, double before, PeopleRule rule)
        {
            if (g.Population <= 0 || before <= g.Population) return;
            var kept = g.LocalJobsPerPerson * before / g.Population;
            g.LocalJobsPerPerson = Math.Max(g.LocalJobsPerPerson, Math.Min(kept, 1.0));
        }

        /// <summary>
        /// Housing demand: where fewer than FreeHousingTarget of the homes are free, unemployment is below
        /// HousingDemandUnemployment and jobs are open, homes are built for the open jobs plus the free share, at most
        /// HousingGrowth of the homes per period, and only on land zoned for homes (ZonedHomes). Bounded: it needs open
        /// jobs and zoned land, and newcomers bring fewer than one local job each. Homes never shrink. Returns the homes
        /// built.
        /// </summary>
        public static double BuildHomes(CityModel c, PeopleRule rule)
        {
            if (c.People.Count == 0) return 0;
            var free = c.FreeHousing();
            var target = rule.FreeHousingTarget * c.Housing;
            var vacancies = c.Vacancies();
            if (free >= target || vacancies <= 0 || c.UnemploymentRate() >= rule.HousingDemandUnemployment) return 0;
            var build = Math.Min(Math.Min(rule.HousingGrowth * c.Housing, vacancies + target - free), c.ZonedHomes - c.Housing);
            if (!(build > 0)) return 0;
            c.Housing += build;
            return build;
        }

        /// <summary>Companies open where selling pays and there is room and staff, and close when idle. Then household use
        /// follows spending power.</summary>
        public static void BusinessesAndSpending(CityModel c, ModelParameters settings, Func<string, double?> sellPrice)
        {
            var e = settings.Economy;
            var groups = settings.PeopleGroups.Select(g => g.Id).ToList();
            foreach (var ind in c.Industries.Values)
            {
                var basePrice = settings.Goods.FirstOrDefault(x => x.Id == ind.Good)?.ProducerPrice ?? 0;
                if (ind.Capacity <= 0 || basePrice <= 0) continue;
                var utilisation = ind.Output / ind.Capacity;
                if (sellPrice(ind.Good) is double s && (s - basePrice) / basePrice > e.EntryPremium && utilisation >= e.EntryUtilisation)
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
                    // Idle companies close; production is untouched (closing idle capacity must not cut output, or output
                    // falls, utilisation falls and closures feed on themselves).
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

        /// <summary>
        /// The region's people step over the given cities (the ones the region simulates together): local jobs, commuting
        /// and migration along links between them, arrivals and departures abroad, then businesses and spending.
        /// </summary>
        /// <param name="cities">The cities taking part; cities without people are skipped.</param>
        /// <param name="sellPrice">Applied selling price of (city, good), or null.</param>
        /// <param name="commutersByLink">If given, receives the daily commuters on each link.</param>
        public static void Step(IReadOnlyList<CityModel> cities, RegionManifest manifest, Func<string, string, double?> sellPrice,
                                IDictionary<string, double>? commutersByLink = null)
        {
            var settings = manifest.Parameters;
            var r = settings.People;
            cities = cities.Where(c => c.People.Count > 0).OrderBy(c => c.CityId, StringComparer.Ordinal).ToList();
            var byId = cities.ToDictionary(c => c.CityId, StringComparer.Ordinal);
            var groups = settings.PeopleGroups.Select(g => g.Id).ToList();

            // 1. Jobs and local employment.
            foreach (var c in cities) Employment(c, settings);

            // Most of each group that may leave each city this period: moves to other cities and departures abroad together.
            var mayLeave = new Dictionary<(string City, string Group), double>();
            foreach (var c in cities)
                foreach (var g in c.People.Values) mayLeave[(c.CityId, g.GroupId)] = r.MaxDepartureShare * g.Population;

            // Usable direct links between these cities, in link-id order (deterministic).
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
                        ga.Unemployed -= n; ga.Employed += n; gb.Vacancies -= n; gb.CommutersIn += n;
                        a.CommutersOut += n; b.CommutersIn += n;
                        if (commutersByLink != null) commutersByLink[l.LinkId] = (commutersByLink.TryGetValue(l.LinkId, out var c) ? c : 0) + n;
                    }

            // 3. Migration toward lower unemployment along any link (for a gap above MigrationMinGap), capped by free homes
            //    at the destination and by what may leave. Movers leave their local jobs behind.
            foreach (var l in links)
                foreach (var (from, to) in new[] { (l.A.CityId, l.B.CityId), (l.B.CityId, l.A.CityId) })
                    foreach (var g in groups)
                    {
                        var a = byId[from]; var b = byId[to];
                        if (!a.People.TryGetValue(g, out var ga) || !b.People.TryGetValue(g, out var gb) || ga.Population <= 0) continue;
                        var ua = ga.Unemployed / ga.Population;
                        var ub = gb.Population > 0 ? gb.Unemployed / gb.Population : 0;
                        var gap = ua - ub - r.MigrationMinGap;
                        if (gap <= 0) continue;
                        var n = Math.Min(Math.Min(r.MigrationRate * gap * ga.Population, r.MaxMigrationShare * ga.Population),
                                         Math.Min(Math.Min(ga.Unemployed, b.FreeHousing()), mayLeave[(from, g)]));
                        if (n <= 0) continue;
                        mayLeave[(from, g)] -= n;
                        var before = ga.Population;
                        ga.Population -= n; ga.Unemployed -= n; a.InternalDepartures += n;
                        // The movers were unemployed: the shops and services they leave stay, so the city they leave
                        // stops losing people once its spare unemployed are gone (otherwise it would keep its usual
                        // unemployment and drain into a growing neighbour for as long as that has open jobs).
                        KeepLocalJobs(ga, before, r);
                        gb.Population += n; b.InternalArrivals += n;
                        // A newcomer takes a vacancy if there is one, otherwise is unemployed there.
                        var hired = Math.Min(n, gb.Vacancies);
                        gb.Employed += hired; gb.Vacancies -= hired; gb.Unemployed += n - hired;
                    }

            // 4. Abroad (within what may still leave), 5. homes where jobs are open, then 6. businesses and spending.
            foreach (var c in cities)
                Abroad(c, r.ImmigrationRate, r.EmigrationThreshold, r.EmigrationRate, r, leaveLimit: g => mayLeave.TryGetValue((c.CityId, g), out var most) ? most : 0);
            foreach (var c in cities) BuildHomes(c, r);
            foreach (var c in cities) BusinessesAndSpending(c, settings, g => sellPrice(c.CityId, g));
        }
    }
}
