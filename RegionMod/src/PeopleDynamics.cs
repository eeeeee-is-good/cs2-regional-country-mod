using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
{
    /// <summary>
    /// People, jobs, homes and businesses, run once per period after goods react (settings: People, Economy, and the
    /// industries' JobsPerUnit):
    ///   jobs from output (industries, shops and offices), city services per home, other local jobs that follow the
    ///   population -> employment -> commuting over short links -> migration along links toward lower unemployment,
    ///   capped by free homes -> arrivals from and departures abroad (departures capped per period) -> homes built where
    ///   jobs are open -> companies open where their zone's demand is positive (step 9d) and close when idle
    ///   -> household spending follows employment -> demand per zone (an estimate).
    /// The pieces are public so the game stand-in can use the local ones (employment, businesses, spending) with its
    /// own, unmodded immigration. Deliberately not forced to balance: lags and caps leave normal unemployment.
    /// </summary>
    public static class PeopleDynamics
    {
        /// <summary>Gives one city a population, homes, shops (when it reports none), zoned land, city services and other
        /// local jobs.</summary>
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
            SetServiceShares(city);
            // Now that it has people, households buy the finished goods it reports, and shops sell to them.
            GoodsDynamics.SetUpHouseholdUse(city, settings);
            SetUpShops(city, settings);
            SetUpLand(city, settings);
            foreach (var g in city.People.Values)
            {
                var shops = ShopJobs(city, settings, g.GroupId);
                g.LocalJobsPerPerson = LocalJobsPerPerson(g.Population, IndustryJobs(city, settings, g.GroupId) - shops,
                                                          ServiceJobs(city, settings, g.GroupId), shops, null, settings.People);
            }
            GoodsDynamics.AnchorToStaff(city, settings);
            Employment(city, settings);
            city.InitialSpending = Spending(city, settings);
            city.Demand = Demand(city, settings);
            GoodsDynamics.FollowPopulation(city);
        }

        /// <summary>
        /// Shops for a city with people that reports none (step 9d): for each commercial industry whose good the city does
        /// not report, its residents' use of that good (population x householdUsePerPerson, plus the retail of the finished
        /// goods they buy) is what the shops sell, at Economy.InitialShopUtilisation of their capacity. A city that reports
        /// the good keeps what it reported (no shops reported = none).
        /// </summary>
        public static void SetUpShops(CityModel city, ModelParameters settings)
        {
            if (city.People.Count == 0) return;
            foreach (var d in settings.Industries.Where(i => i.Zone == ZoneType.Commercial).OrderBy(i => i.Id, StringComparer.Ordinal))
            {
                var good = settings.Goods.FirstOrDefault(g => g.Id == d.Good);
                if (good == null || city.Industries.ContainsKey(d.Id) || city.Uses.ContainsKey(d.Good)) continue;
                var households = city.TotalPopulation() * good.HouseholdUsePerPerson;
                var use = city.Uses[d.Good] = new GoodUse { Good = d.Good, HouseholdBaseUse = households, InitialHouseholdUse = households, HouseholdUse = households };
                GoodsDynamics.UpdateRetailUse(city, settings);
                var sales = use.Total;
                if (!(sales > 0)) continue;
                var utilisation = settings.Economy.InitialShopUtilisation > 0 ? settings.Economy.InitialShopUtilisation : 1;
                var perCompany = d.CapacityPerCompany > 0 ? d.CapacityPerCompany : sales / utilisation;
                city.Industries[d.Id] = new IndustryState
                {
                    IndustryId = d.Id, Good = d.Good, Companies = sales / utilisation / perCompany, CapacityPerCompany = perCompany,
                    BaseOutput = sales, Output = sales,
                };
            }
        }

        /// <summary>Zoned land for every zone not reported: its companies x Economy.InitialSpaceRatio
        /// (InitialExtractionLandRatio for extractors).</summary>
        public static void SetUpLand(CityModel city, ModelParameters settings)
        {
            foreach (ZoneType z in Enum.GetValues(typeof(ZoneType)))
                if (city.Zoned.Get(z) == null)
                    city.Zoned.Set(z, city.BuiltLand(z, settings)
                        * (z == ZoneType.Extraction ? settings.Economy.InitialExtractionLandRatio : settings.Economy.InitialSpaceRatio));
        }

        /// <summary>
        /// Other local jobs (businesses the model does not simulate) per person in one group, when a city is set up. With
        /// its jobs reported, they are the jobs its industries, shops, offices and city services do not account for.
        /// Otherwise all local jobs (city services, shops and these) make up InitialEmploymentRate with the other
        /// industries' jobs, and are at least MinLocalJobShare per person: a city whose industry alone employs everyone
        /// still has shops and services. Never negative; below 1 per person, so growth that brings its own local jobs stays
        /// bounded.
        /// </summary>
        /// <param name="industryJobs">The group's jobs in industries and offices (not shops).</param>
        public static double LocalJobsPerPerson(double population, double industryJobs, double serviceJobs, double shopJobs, double? reportedJobs, PeopleRule rule)
        {
            if (population <= 0) return 0;
            if (reportedJobs is double jobs) return Math.Max(0, jobs - industryJobs - serviceJobs - shopJobs) / population;
            var local = Math.Max(rule.MinLocalJobShare * population, rule.InitialEmploymentRate * population - industryJobs);
            return Math.Max(0, local - serviceJobs - shopJobs) / population;
        }

        public static double JobsPerUnit(ModelParameters settings, string industryId, string group) =>
            settings.Industries.FirstOrDefault(i => i.Id == industryId)?.JobsPerUnit.TryGetValue(group, out var j) == true ? j : 0;

        /// <summary>A group's jobs in every industry at today's output: industries, offices and shops.</summary>
        public static double IndustryJobs(CityModel city, ModelParameters settings, string group) =>
            city.Industries.Values.Sum(i => i.Output * JobsPerUnit(settings, i.IndustryId, group));

        /// <summary>A group's jobs in every industry at what each would make with all the workers it needs
        /// (IndustryState.WantedOutput; today's output until that is worked out): the ones it cannot fill are open jobs.</summary>
        public static double Workplaces(CityModel city, ModelParameters settings, string group) =>
            city.Industries.Values.Sum(i => Math.Max(i.Output, i.WantedOutput ?? i.Output) * JobsPerUnit(settings, i.IndustryId, group));

        /// <summary>A group's jobs in shops (commercial industries) at today's output.</summary>
        public static double ShopJobs(CityModel city, ModelParameters settings, string group) =>
            city.Industries.Values.Where(i => CityModel.ZoneOf(settings, i.IndustryId) == ZoneType.Commercial)
                .Sum(i => i.Output * JobsPerUnit(settings, i.IndustryId, group));

        /// <summary>City service jobs for a group (step 9d): people.serviceJobsPerHome x homes (in people), split over the
        /// groups like the city's people when it was set up (GroupState.ServiceShare; like the groups' default populations
        /// when that is not known). They follow the homes, which are never demolished: they stay when people leave. 0 when
        /// people are not simulated.</summary>
        public static double ServiceJobs(CityModel city, ModelParameters settings, string group)
        {
            if (city.People.Count == 0) return 0;
            double share;
            var known = city.People.Values.Sum(g => Math.Max(0, g.ServiceShare));
            if (known > 0) share = city.People.TryGetValue(group, out var g) ? Math.Max(0, g.ServiceShare) / known : 0;
            else
            {
                var total = settings.PeopleGroups.Sum(x => Math.Max(0, x.DefaultPopulation));
                share = total > 0
                    ? Math.Max(0, settings.PeopleGroups.FirstOrDefault(x => x.Id == group)?.DefaultPopulation ?? 0) / total
                    : settings.PeopleGroups.Any(x => x.Id == group) ? 1.0 / settings.PeopleGroups.Count : 0;
            }
            return settings.People.ServiceJobsPerHome * city.Housing * share;
        }

        /// <summary>Each group's share of the city's people now: how its city services are split (ServiceJobs).</summary>
        public static void SetServiceShares(CityModel city)
        {
            var total = city.TotalPopulation();
            foreach (var g in city.People.Values) g.ServiceShare = total > 0 ? g.Population / total : 0;
        }

        public static double Spending(CityModel c, ModelParameters settings) =>
            c.People.Values.Sum(g => g.Employed + settings.People.UnemployedSpending * g.Unemployed);

        /// <summary>Jobs: workplaces in industries, offices and shops (Workplaces: what each would make fully staffed), city services and the other local jobs of today's
        /// population, and who in the city fills them. Resets commuting.</summary>
        public static void Employment(CityModel c, ModelParameters settings)
        {
            foreach (var g in c.People.Values)
            {
                g.OtherJobs = g.LocalJobsPerPerson * g.Population;
                g.ServiceJobs = ServiceJobs(c, settings, g.GroupId);
                g.ShopJobs = ShopJobs(c, settings, g.GroupId);
                g.Jobs = g.OtherJobs + g.ServiceJobs + Workplaces(c, settings, g.GroupId);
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
        /// <paramref name="leaveLimit"/> of a group, when given). The city services of their homes stay when they go
        /// (ServiceJobs), so unemployment falls as they go and the outflow stops: a city whose industry dies shrinks and
        /// then holds. (Before step 9d people who left for lack of work left all their local jobs behind.)
        /// </summary>
        public static void Abroad(CityModel c, double immigrationRate, double emigrationThreshold, double emigrationRate,
                                  Func<string, double?>? limit = null, Func<string, double?>? leaveLimit = null)
        {
            // The free homes are shared between the groups in proportion to the newcomers each wants (its open jobs): the
            // first group in id order used to take them all, so a city short of skilled workers filled up with basic ones.
            var wanted = c.People.Values.ToDictionary(g => g.GroupId, g => Math.Max(0, immigrationRate * g.Vacancies), StringComparer.Ordinal);
            var totalWanted = wanted.Values.Sum();
            var free = c.FreeHousing();
            var share = totalWanted > free ? free / totalWanted : 1;
            foreach (var g in c.People.Values)
            {
                var arrive = wanted[g.GroupId] * share;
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
                    g.Population -= leave; g.Unemployed -= leave; c.InternationalDepartures += leave;
                }
            }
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

        /// <summary>
        /// Companies open where their zone's demand is positive (step 9d), and close when idle; then household use follows
        /// spending power and the demand per zone is estimated again.
        ///   - Industrial: demand is LOCAL demand for its good, the city's own use against its capacity (CS2 1.7.0f1:
        ///     IndustrialDemandSystem counts local companies' inputs, service upkeep and households through shops; export
        ///     chances do not count).
        ///   - Commercial (shops): what residents spend with them against their capacity.
        ///   - Office: demand for its good (the city's own use, plus what the region's cities buy from it when given:
        ///     nothing has to travel), where graduates are free to staff it.
        ///   - Extraction: opens whenever its zone has a free lot and its companies are busy (EntryUtilisation); CS2
        ///     extractors spawn whenever a lot is free.
        /// At most CompanyGrowth x companies x demand a period, only into free land of the industry's own zone, and only
        /// as many companies as the idle workers of every group it employs can staff (shops excepted: they hire as people
        /// arrive, and sell only what they can staff, GoodsDynamics.StaffedShare). Closures: idle capacity
        /// (utilisation below ExitUtilisation), at most CompanyShrink a period, never below output.
        /// </summary>
        /// <param name="regionalSales">What the region's other cities buy from this city per day, by good; null = none
        /// known (the game stand-in: the game knows only its own city).</param>
        public static void BusinessesAndSpending(CityModel c, ModelParameters settings, Func<string, double>? regionalSales = null)
        {
            var e = settings.Economy;
            foreach (var ind in c.Industries.Values)
            {
                if (ind.Capacity <= 0 || ind.CapacityPerCompany <= 0) continue;
                var zone = CityModel.ZoneOf(settings, ind.IndustryId);
                // How busy its companies are: what they would make with all their workers (WantedOutput) over capacity.
                // Companies short of workers are not idle; companies short of buyers are.
                var wantedOutput = Math.Max(ind.Output, ind.WantedOutput ?? ind.Output);
                var utilisation = wantedOutput / ind.Capacity;
                var demand = IndustryDemand(c, settings, ind, regionalSales);
                var grow = demand is double d ? d > 0 : utilisation >= e.EntryUtilisation;
                if (grow)
                {
                    // New companies need free land of their own zone and workers who could staff them: the unemployed, and
                    // people who could move into free homes or homes still to be built on land zoned for them (their jobs
                    // draw those people in, as in the game). Shops are the exception: they open where residents' spending is
                    // unserved and hire as people arrive; until then they sell only what they can staff.
                    var workers = zone == ZoneType.Commercial ? double.PositiveInfinity : WorkforceCompanies(c, settings, ind);
                    var rate = Math.Max(e.CompanyGrowth * ind.Companies, Math.Max(0, e.MinCompanyGrowth));
                    var add = Math.Min(Math.Min(rate * (demand ?? 1), workers), c.FreeLand(zone, settings));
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
                    var cut = Math.Min(e.CompanyShrink * ind.Companies, (ind.Capacity - wantedOutput) / ind.CapacityPerCompany);
                    if (cut > 0)
                    {
                        ind.Companies -= cut;
                        ind.BaseOutput = Math.Min(ind.BaseOutput, ind.Capacity);
                    }
                }
            }
            StartIndustries(c, settings);
            var spending = Spending(c, settings);
            foreach (var use in c.Uses.Values)
                use.HouseholdBaseUse = use.InitialHouseholdUse * (c.InitialSpending > 0 ? spending / c.InitialSpending : 1);
            GoodsDynamics.FollowPopulation(c);
            c.Demand = Demand(c, settings, regionalSales);
        }

        /// <summary>
        /// A city starts an industry it does not have, as the game does when there is demand (industrial and office only:
        /// extractors need a natural resource, and shops are set up from spending): where it uses a good nobody in it makes,
        /// has free land of the industry's zone, and workers who could staff a company (WorkforceCompanies). At most
        /// Economy.MinCompanyGrowth companies a period, and no more than its use needs; they then grow like any industry.
        /// New companies start making nothing and ramp up (GoodsDynamics.Step). Industries in id order (deterministic).
        /// </summary>
        public static void StartIndustries(CityModel c, ModelParameters settings)
        {
            var e = settings.Economy;
            if (!(e.MinCompanyGrowth > 0) || c.People.Count == 0) return;
            foreach (var d in settings.Industries.Where(i => (i.Zone == ZoneType.Industrial || i.Zone == ZoneType.Office) && i.CapacityPerCompany > 0)
                                                 .OrderBy(i => i.Id, StringComparer.Ordinal))
            {
                if (c.Industries.Values.Any(i => i.Good == d.Good && i.Companies > 0)) continue;
                var asked = c.Use(d.Good);
                var free = c.FreeLand(d.Zone, settings);
                if (!(asked > 0) || !(free > 0)) continue;
                var ind = c.Industries.TryGetValue(d.Id, out var old) ? old : new IndustryState { IndustryId = d.Id, Good = d.Good };
                ind.CapacityPerCompany = d.CapacityPerCompany;
                var add = Math.Min(Math.Min(e.MinCompanyGrowth, free), Math.Min(WorkforceCompanies(c, settings, ind), asked / d.CapacityPerCompany));
                if (!(add > 1e-9)) continue;
                ind.Companies = add;
                ind.BaseOutput = add * d.CapacityPerCompany;   // what they would make selling at the producer price
                ind.Output = 0;
                ind.ReferenceInputCost = null;
                c.Industries[d.Id] = ind;
            }
        }

        /// <summary>
        /// How many more companies of an industry the city could staff: the lowest, over the groups it employs, of the
        /// workers it could have for them over its workers per company. Those are the group's unemployed, plus its share of
        /// the people who could move in (free homes, and homes still to be built on land zoned for homes), less the jobs
        /// already open. So a town with land zoned for homes can take factories whose jobs draw people in, and a town with
        /// none cannot grow factories beyond its own people. Unlimited when it employs nobody.
        /// </summary>
        public static double WorkforceCompanies(CityModel c, ModelParameters settings, IndustryState ind)
        {
            var room = c.FreeHousing() + Math.Max(0, c.ZonedHomes - c.Housing);
            var total = c.TotalPopulation();
            var most = double.PositiveInfinity;
            foreach (var g in c.People.Values)
            {
                var perCompany = JobsPerUnit(settings, ind.IndustryId, g.GroupId) * ind.CapacityPerCompany;
                if (!(perCompany > 0)) continue;
                var share = total > 0 ? g.Population / total : 0;
                most = Math.Min(most, Math.Max(0, g.Unemployed + share * room - Math.Max(0, g.Vacancies)) / perCompany);
            }
            return most;
        }

        /// <summary>How many companies of an industry the city's idle workers can staff: the lowest, over the groups it
        /// employs, of the group's unemployed over its workers per company. Unlimited when it employs nobody.</summary>
        public static double IdleWorkerCompanies(CityModel c, ModelParameters settings, IndustryState ind)
        {
            var most = double.PositiveInfinity;
            foreach (var g in c.People.Values)
            {
                var perCompany = JobsPerUnit(settings, ind.IndustryId, g.GroupId) * ind.CapacityPerCompany;
                if (perCompany > 0) most = Math.Min(most, Math.Max(0, g.Unemployed) / perCompany);
            }
            return most;
        }

        /// <summary>
        /// Demand for one industry's companies, -1 to 1 (step 9d), from what it is asked for against its capacity (all the
        /// city's industries making its good): its city's use of the good, plus, for an office, what the region's cities
        /// buy from it. Above EntryUtilisation it rises to 1 at full capacity; below ExitUtilisation it falls to -1 at
        /// nothing; in between it is 0. A good nobody here makes but the city uses: 1. null for an extractor, which has no
        /// demand (it opens whenever a lot is free).
        /// </summary>
        public static double? IndustryDemand(CityModel c, ModelParameters settings, IndustryState ind, Func<string, double>? regionalSales = null)
        {
            var zone = CityModel.ZoneOf(settings, ind.IndustryId);
            if (zone == ZoneType.Extraction) return null;
            var regional = zone == ZoneType.Office || zone == ZoneType.Industrial && settings.Economy.RegionalOrdersCount;
            var asked = c.Use(ind.Good) + (regional && regionalSales != null ? Math.Max(0, regionalSales(ind.Good)) : 0);
            var capacity = c.Capacity(ind.Good);
            if (capacity <= 0) return asked > 0 ? 1 : 0;
            return Band(asked / capacity, settings.Economy);
        }

        private static double Band(double u, EconomyRule e)
        {
            if (u >= e.EntryUtilisation) return e.EntryUtilisation >= 1 ? (u > 1 ? 1 : 0) : Math.Min(1, (u - e.EntryUtilisation) / (1 - e.EntryUtilisation));
            if (u <= e.ExitUtilisation) return e.ExitUtilisation <= 0 ? 0 : -Math.Min(1, (e.ExitUtilisation - u) / e.ExitUtilisation);
            return 0;
        }

        /// <summary>
        /// The ESTIMATED demand per zone, -100 to 100, in the shape of the game's demand bars (V-38), from what drives
        /// growth here:
        ///   - residential: open jobs, few free homes and low unemployment (as BuildHomes): 100 x the least of
        ///     (1 - free homes / the free-home target), (open jobs / the free-home target) and
        ///     (1 - unemployment / HousingDemandUnemployment); positive exactly when homes would be built (zoned land aside);
        ///   - commercial, industrial, office: the companies-weighted average of their industries' demand
        ///     (IndustryDemand); industrial and office demand count only as far as the workers the city could have
        ///     (WorkforceCompanies: its unemployed and room for newcomers) can staff a new company, as CS2's demand has a
        ///     workforce factor. A zone with no companies: demand for an industry the city could start (StartDemand).
        /// Never written to the game: the mod only compares it with the game's own figures.
        /// </summary>
        public static ZoneDemand Demand(CityModel c, ModelParameters settings, Func<string, double>? regionalSales = null) => new ZoneDemand
        {
            Residential = 100 * Residential(c, settings.People),
            Commercial = 100 * ZoneFigure(c, settings, ZoneType.Commercial, regionalSales),
            Industrial = 100 * ZoneFigure(c, settings, ZoneType.Industrial, regionalSales),
            Office = 100 * ZoneFigure(c, settings, ZoneType.Office, regionalSales),
        };

        private static double Residential(CityModel c, PeopleRule rule)
        {
            if (c.People.Count == 0) return 0;
            var target = rule.FreeHousingTarget * c.Housing;
            var free = c.FreeHousing();
            var homes = target > 0 ? 1 - free / target : free > 0 ? -1 : 1;
            var jobs = target > 0 ? c.Vacancies() / target : c.Vacancies() > 0 ? 1 : 0;
            var u = c.UnemploymentRate();
            var work = rule.HousingDemandUnemployment > 0 ? 1 - u / rule.HousingDemandUnemployment : u > 0 ? -1 : 1;
            return Math.Max(-1, Math.Min(1, Math.Min(homes, Math.Min(jobs, work))));
        }

        private static double ZoneFigure(CityModel c, ModelParameters settings, ZoneType zone, Func<string, double>? regionalSales)
        {
            var industries = c.Industries.Values.Where(i => CityModel.ZoneOf(settings, i.IndustryId) == zone && i.Companies > 0).ToList();
            var weight = industries.Sum(i => i.Companies);
            if (weight <= 0) return StartDemand(c, settings, zone);
            double sum = 0;
            foreach (var i in industries)
            {
                var d = IndustryDemand(c, settings, i, regionalSales) ?? 0;
                if (zone != ZoneType.Commercial && d > 0) d *= Math.Min(1, WorkforceCompanies(c, settings, i));
                sum += d * i.Companies;
            }
            return Math.Max(-1, Math.Min(1, sum / weight));
        }

        /// <summary>Demand in a zone where the city has no companies yet: 1 x the workers it could have for a company, for the
        /// first industry of the zone it could start (StartIndustries: it uses the good, and the zone has free land); else 0.</summary>
        private static double StartDemand(CityModel c, ModelParameters settings, ZoneType zone)
        {
            if (zone == ZoneType.Commercial || zone == ZoneType.Extraction || !(settings.Economy.MinCompanyGrowth > 0) || c.People.Count == 0) return 0;
            if (!(c.FreeLand(zone, settings) > 0)) return 0;
            var best = 0.0;
            foreach (var d in settings.Industries.Where(i => i.Zone == zone && i.CapacityPerCompany > 0).OrderBy(i => i.Id, StringComparer.Ordinal))
            {
                if (!(c.Use(d.Good) > 0) || c.Industries.Values.Any(i => i.Good == d.Good && i.Companies > 0)) continue;
                var probe = new IndustryState { IndustryId = d.Id, Good = d.Good, CapacityPerCompany = d.CapacityPerCompany };
                best = Math.Max(best, Math.Min(1, WorkforceCompanies(c, settings, probe)));
            }
            return best;
        }

        /// <summary>
        /// The region's people step over the given cities (the ones the region simulates together): local jobs, commuting
        /// and migration along links between them, arrivals and departures abroad, then businesses and spending.
        /// </summary>
        /// <param name="cities">The cities taking part; cities without people are skipped.</param>
        /// <param name="regionalSales">What the region's other cities buy from (city, good) per day, or null (none known).</param>
        /// <param name="commutersByLink">If given, receives the daily commuters on each link.</param>
        /// <param name="visitorsByLink">If given, receives the visitors on each link (step 9e).</param>
        /// <param name="incomingTrips">Trips by residents of cities not taking part (the loaded city, read from the game):
        /// credited to the cities here they can reach (step 9e).</param>
        public static void Step(IReadOnlyList<CityModel> cities, RegionManifest manifest, Func<string, string, double>? regionalSales = null,
                                IDictionary<string, double>? commutersByLink = null, IDictionary<string, double>? visitorsByLink = null,
                                IReadOnlyList<TripsOut>? incomingTrips = null)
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
                {
                    var a = byId[from]; var b = byId[to];
                    // Movers per group, then the destination's free homes shared between the groups in proportion (not
                    // first come, first served in group order).
                    var movers = new List<(string Group, double N)>();
                    foreach (var g in groups)
                    {
                        if (!a.People.TryGetValue(g, out var ga) || !b.People.TryGetValue(g, out var gb) || ga.Population <= 0) continue;
                        var ua = ga.Unemployed / ga.Population;
                        var ub = gb.Population > 0 ? gb.Unemployed / gb.Population : 0;
                        var gap = ua - ub - r.MigrationMinGap;
                        if (gap <= 0) continue;
                        var want = Math.Min(Math.Min(r.MigrationRate * gap * ga.Population, r.MaxMigrationShare * ga.Population),
                                            Math.Min(ga.Unemployed, mayLeave[(from, g)]));
                        if (want > 0) movers.Add((g, want));
                    }
                    var room = b.FreeHousing();
                    var wanted = movers.Sum(m => m.N);
                    var scale = wanted > room ? room / wanted : 1;
                    foreach (var (g, want) in movers)
                    {
                        var ga = a.People[g]; var gb = b.People[g];
                        var n = want * scale;
                        if (n <= 0) continue;
                        mayLeave[(from, g)] -= n;
                        ga.Population -= n; ga.Unemployed -= n; a.InternalDepartures += n;
                        // The movers were unemployed: the city services of the homes they leave stay, so the city they
                        // leave stops losing people once its spare unemployed are gone (otherwise it would keep its usual
                        // unemployment and drain into a growing neighbour for as long as that has open jobs).
                        gb.Population += n; b.InternalArrivals += n;
                        // A newcomer takes a vacancy if there is one, otherwise is unemployed there.
                        var hired = Math.Min(n, gb.Vacancies);
                        gb.Employed += hired; gb.Vacancies -= hired; gb.Unemployed += n - hired;
                    }
                }

            // 4. Abroad (within what may still leave), 5. homes where jobs are open, 6. visits (step 9e: nobody moves, the
            //    spending does), then 7. businesses and spending.
            foreach (var c in cities)
                Abroad(c, r.ImmigrationRate, r.EmigrationThreshold, r.EmigrationRate, leaveLimit: g => mayLeave.TryGetValue((c.CityId, g), out var most) ? most : 0);
            foreach (var c in cities) BuildHomes(c, r);
            Visits(cities, manifest, visitorsByLink, incomingTrips);
            foreach (var c in cities)
                BusinessesAndSpending(c, settings, regionalSales == null ? null : g => regionalSales(c.CityId, g));
        }

        /// <summary>A city's attraction for visitors and tourists (step 9e): its shops' capacity for the visit good, a day.</summary>
        public static double Attraction(CityModel c, string good) => Math.Max(0, c.Capacity(good));

        /// <summary>
        /// The cities each city's residents can visit (step 9e): for each pair joined by a direct link that is not broken and
        /// no longer than VisitRule.TripMaxKm, the shortest such link (the first by link id on a tie). Either direction:
        /// visitors go and come back. Keyed by city id, destinations in city id order.
        /// </summary>
        public static SortedDictionary<string, List<(string City, string LinkId, double Km)>> TripReach(RegionManifest manifest, VisitRule rule)
        {
            var best = new SortedDictionary<string, SortedDictionary<string, (string LinkId, double Km)>>(StringComparer.Ordinal);
            foreach (var l in manifest.Links.Where(l => !l.Broken && l.DistanceKm <= rule.TripMaxKm && l.A.CityId != l.B.CityId)
                                            .OrderBy(l => l.LinkId, StringComparer.Ordinal))
                foreach (var (from, to) in new[] { (l.A.CityId, l.B.CityId), (l.B.CityId, l.A.CityId) })
                {
                    if (!best.TryGetValue(from, out var dests)) best[from] = dests = new SortedDictionary<string, (string, double)>(StringComparer.Ordinal);
                    if (!dests.TryGetValue(to, out var known) || l.DistanceKm < known.Km) dests[to] = (l.LinkId, l.DistanceKm);
                }
            var reach = new SortedDictionary<string, List<(string City, string LinkId, double Km)>>(StringComparer.Ordinal);
            foreach (var kv in best) reach[kv.Key] = kv.Value.Select(d => (d.Key, d.Value.LinkId, d.Value.Km)).ToList();
            return reach;
        }

        /// <summary>
        /// Visiting over the given cities for one period (step 9e, settings: Visits). Nobody moves: populations never change.
        ///   1. Tourists from abroad: VisitRule.TouristRate x each city's attraction (Attraction); each spends TouristSpending
        ///      there.
        ///   2. Each city's residents: residents x DayTripShare day trips and x OvernightShare overnight stays, when some
        ///      linked city here within TripMaxKm has shops (TripReach); split over those cities by pull, attraction / (1 +
        ///      km / DistanceDecayKm). What they spend (DayTripSpending, OvernightSpending) is taken from their home's use of
        ///      the visit good (GoodUse.SpendingAway; the trips are scaled down so that is never more than its households'
        ///      use) and added to the visited city's (GoodUse.VisitorSpending): spending between these cities is moved,
        ///      never made or lost.
        ///   3. Trips by residents of a city not here (<paramref name="incomingTrips"/>: the loaded city's, which the game
        ///      decided and the mod only reads) are split the same way over the cities here they can reach, and credited to
        ///      them; the rest went somewhere outside the region.
        /// Every city here starts the period with no visitors. A missing visit good, or no visiting settings, means none.
        /// </summary>
        public static void Visits(IReadOnlyList<CityModel> cities, RegionManifest manifest, IDictionary<string, double>? visitorsByLink = null,
                                  IReadOnlyList<TripsOut>? incomingTrips = null)
        {
            var rule = manifest.Parameters.Visits;
            var list = cities.Where(c => c.People.Count > 0).OrderBy(c => c.CityId, StringComparer.Ordinal).ToList();
            foreach (var c in list) ResetVisits(c);
            var good = rule == null ? null : manifest.Parameters.Goods.FirstOrDefault(g => g.Id == rule.Good);
            if (rule == null || good == null) return;
            var byId = list.ToDictionary(c => c.CityId, StringComparer.Ordinal);

            // 1. Tourists from abroad.
            foreach (var c in list)
            {
                var tourists = Math.Max(0, rule.TouristRate) * Attraction(c, good.Id);
                if (!(tourists > 0)) continue;
                c.Visits.TouristsIn += tourists;
                Use(c, good.Id).VisitorSpending += tourists * Math.Max(0, rule.TouristSpending);
            }

            // 2. Residents' trips to the other cities here, 3. trips from a city not here.
            var reach = TripReach(manifest, rule);
            List<(CityModel City, string LinkId, double Pull)> Destinations(string from) =>
                (reach.TryGetValue(from, out var d) ? d : new List<(string City, string LinkId, double Km)>())
                    .Where(x => byId.ContainsKey(x.City))
                    .Select(x => (byId[x.City], x.LinkId, Attraction(byId[x.City], good.Id) / (1 + x.Km / Math.Max(1e-9, rule.DistanceDecayKm))))
                    .Where(x => x.Item3 > 0).ToList();
            foreach (var c in list)
            {
                var destinations = Destinations(c.CityId);
                if (destinations.Count == 0 || !c.Uses.TryGetValue(good.Id, out var home)) continue;
                var residents = c.TotalPopulation();
                // Home competes with the destinations: residents of a city with far more shops than its neighbours mostly
                // stay home, so a big city's trips don't all land on a small town (found in step 9f: 4,400 visitors a day
                // to a town of 3,000 next to a city of 200,000).
                var away = destinations.Sum(d => d.Pull);
                var stay = Math.Max(0, rule.HomeWeight) * Attraction(c, good.Id);
                var travel = away + stay > 0 ? away / (away + stay) : 1;
                var (day, night) = (residents * Math.Max(0, rule.DayTripShare) * travel, residents * Math.Max(0, rule.OvernightShare) * travel);
                var spending = day * Math.Max(0, rule.DayTripSpending) + night * Math.Max(0, rule.OvernightSpending);
                if (!(day + night > 0)) continue;
                // Residents can spend away only what they spend at all.
                var scale = spending > 0 ? Math.Min(1, Math.Max(0, home.HouseholdUse + home.RetailUse) / spending) : 1;
                (day, night) = (day * scale, night * scale);
                c.Visits.DayTripsOut += day;
                c.Visits.OvernightStaysOut += night;
                home.SpendingAway += spending * scale;
                Spread(destinations, day, night, rule, good.Id, visitorsByLink);
            }
            foreach (var t in (incomingTrips ?? Array.Empty<TripsOut>()).OrderBy(t => t.FromCityId, StringComparer.Ordinal))
            {
                if (byId.ContainsKey(t.FromCityId)) continue;   // a city here makes its own trips
                var destinations = Destinations(t.FromCityId);
                if (destinations.Count == 0) continue;
                // As for the region's own cities, home competes: only this share of the trips is credited here; the rest
                // went beyond the region (the game sends Travel trips to outside connections).
                var away = destinations.Sum(d => d.Pull);
                var stay = Math.Max(0, rule.HomeWeight) * Math.Max(0, t.HomeAttraction);
                var share = away + stay > 0 ? away / (away + stay) : 1;
                Spread(destinations, Math.Max(0, t.DayTrips) * share, Math.Max(0, t.OvernightStays) * share, rule, good.Id, visitorsByLink);
            }
        }

        private static void Spread(List<(CityModel City, string LinkId, double Pull)> destinations, double day, double night, VisitRule rule,
                                   string good, IDictionary<string, double>? visitorsByLink)
        {
            var total = destinations.Sum(d => d.Pull);
            foreach (var (city, linkId, pull) in destinations)
            {
                var share = pull / total;
                var visitors = (day + night) * share;
                city.Visits.VisitorsIn += visitors;
                Use(city, good).VisitorSpending += share * (day * Math.Max(0, rule.DayTripSpending) + night * Math.Max(0, rule.OvernightSpending));
                if (visitorsByLink != null && visitors > 0)
                    visitorsByLink[linkId] = (visitorsByLink.TryGetValue(linkId, out var v) ? v : 0) + visitors;
            }
        }

        /// <summary>
        /// The game stand-in's own visiting for one period (step 9e, SIMULATOR ONLY: in CS2 the game does this itself, and
        /// the mod never adds visitors to the loaded city). Tourists come from abroad (TouristRate x attraction, as
        /// TourismSystem spawns them from the city's attractiveness), and residents x DayTripShare and x OvernightShare go
        /// out on Travel leisure trips whatever lies beyond the city's outside connections (V-42), taking their spending with
        /// them. Nobody from the region's other cities is added. The mod reads the trips out (CitySnapshot.Visits).
        /// </summary>
        public static void GameVisits(CityModel c, ModelParameters settings)
        {
            var rule = settings.Visits;
            ResetVisits(c);
            var good = rule == null ? null : settings.Goods.FirstOrDefault(g => g.Id == rule.Good);
            if (rule == null || good == null || c.People.Count == 0 || !c.Uses.TryGetValue(good.Id, out var home)) return;
            var tourists = Math.Max(0, rule.TouristRate) * Attraction(c, good.Id);
            c.Visits.TouristsIn = tourists;
            home.VisitorSpending = tourists * Math.Max(0, rule.TouristSpending);
            var residents = c.TotalPopulation();
            var (day, night) = (residents * Math.Max(0, rule.DayTripShare), residents * Math.Max(0, rule.OvernightShare));
            var spending = day * Math.Max(0, rule.DayTripSpending) + night * Math.Max(0, rule.OvernightSpending);
            if (!(day + night > 0)) return;
            var scale = spending > 0 ? Math.Min(1, Math.Max(0, home.HouseholdUse + home.RetailUse) / spending) : 1;
            c.Visits.DayTripsOut = day * scale;
            c.Visits.OvernightStaysOut = night * scale;
            home.SpendingAway = spending * scale;
        }

        private static void ResetVisits(CityModel c)
        {
            c.Visits = new VisitState();
            foreach (var u in c.Uses.Values) { u.VisitorSpending = 0; u.SpendingAway = 0; }
        }

        private static GoodUse Use(CityModel c, string good)
        {
            if (!c.Uses.TryGetValue(good, out var use)) c.Uses[good] = use = new GoodUse { Good = good };
            return use;
        }
    }

    /// <summary>Trips out of a city that the region does not simulate this period: the loaded city's residents' day trips
    /// and overnight stays, as the game made them (step 9e, read only, V-42).</summary>
    public sealed class TripsOut
    {
        public string FromCityId { get; set; } = "";
        public double DayTrips { get; set; }
        public double OvernightStays { get; set; }
        /// <summary>The home city's own attraction (its shops' capacity for the visit good): with visits.homeWeight, only
        /// part of its trips go to the region's cities, the rest leave the region.</summary>
        public double HomeAttraction { get; set; }
    }
}
