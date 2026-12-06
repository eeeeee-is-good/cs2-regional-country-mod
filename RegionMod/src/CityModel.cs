using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
{
    public sealed class RaisedDemand
    {
        public double TargetCompanies { get; set; }
        public int DaysLeft { get; set; }
    }

    /// <summary>One group of people in one city (settings: PeopleGroups).</summary>
    public sealed class GroupState
    {
        public string GroupId { get; set; } = "";
        public double Population { get; set; }
        /// <summary>Local jobs (shops and services: the jobs not tied to the simulated industries) per person. They follow
        /// the population: newcomers bring them, and they go with people who move to another city. People who leave
        /// the country because there is no work leave theirs behind (PeopleDynamics.Abroad).</summary>
        public double LocalJobsPerPerson { get; set; }
        /// <summary>Local jobs this period: LocalJobsPerPerson x Population (PeopleDynamics.Employment).</summary>
        public double OtherJobs { get; set; }
        /// <summary>Workers of this group commuting in from other cities in the last period (they staff industries too).</summary>
        public double CommutersIn { get; set; }
        // Results of the last period
        public double Jobs { get; set; }
        public double Employed { get; set; }
        public double Unemployed { get; set; }
        public double Vacancies { get; set; }
    }

    /// <summary>
    /// One city as groups with numbers: its industries, what it uses of each good, and (when people are simulated) its
    /// people, homes and the flows in and out. Never individual buildings, companies or people.
    /// </summary>
    public sealed class CityModel
    {
        public string CityId { get; set; } = "";
        /// <summary>By industry id.</summary>
        public SortedDictionary<string, IndustryState> Industries { get; set; } = new SortedDictionary<string, IndustryState>(StringComparer.Ordinal);
        /// <summary>By good id.</summary>
        public SortedDictionary<string, GoodUse> Uses { get; set; } = new SortedDictionary<string, GoodUse>(StringComparer.Ordinal);
        /// <summary>By group id. Empty when people are not simulated.</summary>
        public SortedDictionary<string, GroupState> People { get; set; } = new SortedDictionary<string, GroupState>(StringComparer.Ordinal);

        /// <summary>Homes, in people. Grows where there is housing demand (PeopleDynamics.BuildHomes); never shrinks by
        /// itself (abandoned homes stay).</summary>
        public double Housing { get; set; }
        /// <summary>Homes the player has zoned for, in people: homes are only built up to this. Only the player zones
        /// (in the loaded city, or a change made in the sandbox); a closed city never zones by itself.</summary>
        public double ZonedHomes { get; set; }
        public double CommutersOut { get; set; }
        public double CommutersIn { get; set; }
        // Cumulative flows: moves between cities cancel across the region; only flows abroad change the total.
        public double InternalArrivals { get; set; }
        public double InternalDepartures { get; set; }
        public double InternationalArrivals { get; set; }
        public double InternationalDepartures { get; set; }
        /// <summary>Spending power at the start; household use is scaled by current / initial.</summary>
        public double InitialSpending { get; set; }
        /// <summary>Raised demand for an industry (by id): companies it should grow to, and days left. Set by the mod in
        /// the loaded city (V-21); the game opens companies toward it where there is room and staff.</summary>
        public SortedDictionary<string, RaisedDemand> RaisedDemand { get; set; } = new SortedDictionary<string, RaisedDemand>(StringComparer.Ordinal);

        public IEnumerable<string> Goods() => Industries.Values.Select(i => i.Good).Concat(Uses.Keys).Distinct().OrderBy(g => g, StringComparer.Ordinal);
        public double Output(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Output);
        public double Capacity(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Capacity);
        public double Companies(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Companies);
        public double Use(string good) => Uses.TryGetValue(good, out var u) ? u.Total : 0;

        public double TotalPopulation() => People.Values.Sum(p => p.Population);
        public double UnemploymentRate() => TotalPopulation() > 0 ? People.Values.Sum(p => p.Unemployed) / TotalPopulation() : 0;
        public double FreeHousing() => Math.Max(0, Housing - TotalPopulation());
        public double Vacancies() => People.Values.Sum(p => p.Vacancies);

        /// <summary>
        /// Builds a city from what it reported. For each good: the industry that makes it (from the settings; one per
        /// good is assumed, or an unnamed one if none is defined) gets the reported companies and capacity, and the
        /// reported use is split into business use and household use (Economy.BusinessShareOfUse; for goods with a stage,
        /// see GoodsDynamics.SetUpHouseholdUse). A city whose output or
        /// use of a good is unknown does not take part in that good. Reported people (population, employed, jobs by
        /// group) and homes are taken as they are; local jobs per person come from the reported jobs, or from the rule
        /// when jobs are not reported (PeopleDynamics.LocalJobsPerPerson). A city that reports no people has none until
        /// PeopleDynamics.Attach.
        /// </summary>
        public static CityModel FromSnapshot(CitySnapshot snapshot, ModelParameters settings)
        {
            var city = new CityModel { CityId = snapshot.CityId };
            var reported = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var obs in snapshot.Resources)
            {
                if (obs.RealizedOutputPerGameDay is not double output || obs.InputUsePerGameDay is not double use) continue;
                var capacity = obs.CapacityEstimatePerGameDay ?? output;
                var industry = settings.Industries.FirstOrDefault(i => i.Good == obs.ResourceId);
                if (capacity > 0 || output > 0)
                {
                    var perCompany = industry?.CapacityPerCompany > 0 ? industry.CapacityPerCompany : Math.Max(capacity, 1);
                    var companies = obs.ProducerCompanyCount is int n && n > 0 ? n : capacity / perCompany;
                    city.Industries[industry?.Id ?? obs.ResourceId + "-producers"] = new IndustryState
                    {
                        IndustryId = industry?.Id ?? obs.ResourceId + "-producers",
                        Good = obs.ResourceId,
                        Companies = companies,
                        CapacityPerCompany = companies > 0 ? capacity / companies : perCompany,
                        BaseOutput = output,
                        Output = output,
                    };
                }
                reported[obs.ResourceId] = use;
                city.Uses[obs.ResourceId] = new GoodUse { Good = obs.ResourceId };
            }
            // Of what the city reported using, its own industries' inputs come first; the rest is split between other
            // businesses and households.
            GoodsDynamics.UpdateChainUse(city, settings);
            foreach (var use in city.Uses.Values)
            {
                var rest = Math.Max(0, (reported.TryGetValue(use.Good, out var r) ? r : 0) - use.ChainUse);
                use.BusinessUse = rest * settings.Economy.BusinessShareOfUse;
                use.HouseholdBaseUse = use.InitialHouseholdUse = use.HouseholdUse = rest * (1 - settings.Economy.BusinessShareOfUse);
            }

            if (snapshot.People.Count > 0)
            {
                foreach (var g in snapshot.People)
                {
                    var population = g.Population ?? 0;
                    var industryJobs = PeopleDynamics.IndustryJobs(city, settings, g.GroupId);
                    var perPerson = PeopleDynamics.LocalJobsPerPerson(population, industryJobs, g.Jobs, settings.People);
                    var jobs = g.Jobs ?? perPerson * population + industryJobs;
                    var employed = Math.Min(population, g.Employed ?? Math.Min(population, jobs));
                    city.People[g.GroupId] = new GroupState
                    {
                        GroupId = g.GroupId, Population = population, Jobs = jobs, Employed = employed,
                        Unemployed = population - employed, Vacancies = Math.Max(0, jobs - employed),
                        LocalJobsPerPerson = perPerson, OtherJobs = perPerson * population,
                    };
                }
                city.Housing = snapshot.Housing ?? city.TotalPopulation() * settings.People.InitialHousingRatio;
                city.ZonedHomes = snapshot.ZonedHomes ?? city.Housing * settings.People.ZonedHousingRatio;
                foreach (var ind in city.Industries.Values) ind.Space = ind.Companies * settings.Economy.InitialSpaceRatio;
                city.InitialSpending = PeopleDynamics.Spending(city, settings);
            }
            GoodsDynamics.SetUpHouseholdUse(city, settings);
            return city;
        }

        /// <summary>A deep copy: a save, or the mod's estimate, never shares state with the live city.</summary>
        public CityModel Clone() => new CityModel
        {
            CityId = CityId, Housing = Housing, ZonedHomes = ZonedHomes, CommutersOut = CommutersOut, CommutersIn = CommutersIn,
            InternalArrivals = InternalArrivals, InternalDepartures = InternalDepartures,
            InternationalArrivals = InternationalArrivals, InternationalDepartures = InternationalDepartures, InitialSpending = InitialSpending,
            RaisedDemand = new SortedDictionary<string, RaisedDemand>(RaisedDemand.ToDictionary(kv => kv.Key,
                kv => new RaisedDemand { TargetCompanies = kv.Value.TargetCompanies, DaysLeft = kv.Value.DaysLeft }), StringComparer.Ordinal),
            Industries = new SortedDictionary<string, IndustryState>(Industries.ToDictionary(kv => kv.Key, kv => new IndustryState
            {
                IndustryId = kv.Value.IndustryId, Good = kv.Value.Good, Companies = kv.Value.Companies, CapacityPerCompany = kv.Value.CapacityPerCompany,
                Space = kv.Value.Space, BaseOutput = kv.Value.BaseOutput, Output = kv.Value.Output, ReferenceInputCost = kv.Value.ReferenceInputCost,
            }), StringComparer.Ordinal),
            Uses = new SortedDictionary<string, GoodUse>(Uses.ToDictionary(kv => kv.Key, kv => new GoodUse
            {
                Good = kv.Value.Good, BusinessUse = kv.Value.BusinessUse, ChainUse = kv.Value.ChainUse, HouseholdBaseUse = kv.Value.HouseholdBaseUse,
                InitialHouseholdUse = kv.Value.InitialHouseholdUse, HouseholdUse = kv.Value.HouseholdUse, ReferencePrice = kv.Value.ReferencePrice,
            }), StringComparer.Ordinal),
            People = new SortedDictionary<string, GroupState>(People.ToDictionary(kv => kv.Key, kv => new GroupState
            {
                GroupId = kv.Value.GroupId, Population = kv.Value.Population, LocalJobsPerPerson = kv.Value.LocalJobsPerPerson,
                OtherJobs = kv.Value.OtherJobs, CommutersIn = kv.Value.CommutersIn, Jobs = kv.Value.Jobs,
                Employed = kv.Value.Employed, Unemployed = kv.Value.Unemployed, Vacancies = kv.Value.Vacancies,
            }), StringComparer.Ordinal),
        };

        /// <summary>The city's figures as the mod reports them, using <paramref name="template"/> for its outside
        /// connections and for which figures it knows (an unknown capacity stays unknown).</summary>
        public CitySnapshot ToSnapshot(CitySnapshot template, int seq, double? gameDays) => new CitySnapshot
        {
            Version = template.Version, CityId = template.CityId, Seq = seq, GameDays = gameDays,
            OutsideConnections = template.OutsideConnections.ToList(),
            Resources = Figures(template),
            People = People.Values.Select(g => new GroupObservation { GroupId = g.GroupId, Population = g.Population, Employed = g.Employed, Jobs = g.Jobs }).ToList(),
            Housing = People.Count > 0 ? Housing : (double?)null,
            ZonedHomes = People.Count > 0 ? ZonedHomes : (double?)null,
        };

        /// <summary>The city's figures as the mod would report them on save (seq + 1, one more game day).</summary>
        public CitySnapshot Republish(CitySnapshot previous) => ToSnapshot(previous, previous.Seq + 1, previous.GameDays + 1);

        private List<ResourceObservation> Figures(CitySnapshot previous)
        {
            return previous.Resources.Select(r =>
                {
                    if (!Uses.ContainsKey(r.ResourceId) && !Industries.Values.Any(i => i.Good == r.ResourceId)) return r;
                    return new ResourceObservation
                    {
                        ResourceId = r.ResourceId,
                        RealizedOutputPerGameDay = Output(r.ResourceId),
                        InputUsePerGameDay = Use(r.ResourceId),
                        CapacityEstimatePerGameDay = r.CapacityEstimatePerGameDay == null ? (double?)null : Capacity(r.ResourceId),
                        ProducerCompanyCount = r.ProducerCompanyCount == null ? (int?)null : (int)Math.Round(Companies(r.ResourceId)),
                    };
                }).ToList();
        }
    }
}
