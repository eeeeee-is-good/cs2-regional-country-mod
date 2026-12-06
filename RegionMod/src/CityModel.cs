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

    /// <summary>
    /// One city's visiting this period (step 9e, PeopleDynamics.Visits; the stand-in's own, PeopleDynamics.GameVisits): all
    /// ESTIMATES, per day. Visitors are not people moving: nobody here counts toward a population.
    /// </summary>
    public sealed class VisitState
    {
        /// <summary>Residents on a day trip to another city.</summary>
        public double DayTripsOut { get; set; }
        /// <summary>Residents away on an overnight stay in another city.</summary>
        public double OvernightStaysOut { get; set; }
        /// <summary>Residents of the region's other cities visiting here (day trips and overnight stays).</summary>
        public double VisitorsIn { get; set; }
        /// <summary>Tourists from abroad here.</summary>
        public double TouristsIn { get; set; }

        public VisitState Copy() => new VisitState { DayTripsOut = DayTripsOut, OvernightStaysOut = OvernightStaysOut, VisitorsIn = VisitorsIn, TouristsIn = TouristsIn };
    }

    /// <summary>One group of people in one city (settings: PeopleGroups).</summary>
    public sealed class GroupState
    {
        public string GroupId { get; set; } = "";
        public double Population { get; set; }
        /// <summary>Other local jobs per person: businesses the model does not simulate (not its industries, shops, offices
        /// or city services). Set when the city is set up, to make up its employment rate (PeopleDynamics.LocalJobsPerPerson);
        /// they follow the population, newcomers bringing them and leavers taking them. (Before step 9d they were all the
        /// local jobs, and people who left for lack of work left theirs behind; city services per home and shops that
        /// follow spending do that now.)</summary>
        public double LocalJobsPerPerson { get; set; }
        /// <summary>Other local jobs this period: LocalJobsPerPerson x Population (PeopleDynamics.Employment).</summary>
        public double OtherJobs { get; set; }
        /// <summary>City service jobs this period (people.serviceJobsPerHome x homes, this group's share).</summary>
        public double ServiceJobs { get; set; }
        /// <summary>Shop jobs this period: the commercial industries' output x their jobs per unit for this group.</summary>
        public double ShopJobs { get; set; }
        /// <summary>This group's share of the city's people when the city was set up: its share of the city services.</summary>
        public double ServiceShare { get; set; }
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
        /// <summary>Land zoned for companies per zone, built or not, in company slots: companies open only into the free
        /// part of their own zone. Only the player zones. A zone left null (a file from before step 9d) is the sum of its
        /// industries' old per-industry Space.</summary>
        public ZoneFigures Zoned { get; set; } = new ZoneFigures();
        /// <summary>The ESTIMATED demand per zone, -100 to 100, at the end of the last period (PeopleDynamics.Demand).</summary>
        public ZoneDemand Demand { get; set; } = new ZoneDemand();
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
        /// <summary>Visiting in the last period (step 9e): ESTIMATES. The spending is on the visit good's GoodUse.</summary>
        public VisitState Visits { get; set; } = new VisitState();

        public IEnumerable<string> Goods() => Industries.Values.Select(i => i.Good).Concat(Uses.Keys).Distinct().OrderBy(g => g, StringComparer.Ordinal);
        public double Output(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Output);
        public double Capacity(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Capacity);
        public double Companies(string good) => Industries.Values.Where(i => i.Good == good).Sum(i => i.Companies);
        public double Use(string good) => Uses.TryGetValue(good, out var u) ? u.Total : 0;

        /// <summary>The zone an industry's companies need (settings), industrial when it has no definition.</summary>
        public static ZoneType ZoneOf(ModelParameters settings, string industryId) =>
            settings.Industries.FirstOrDefault(i => i.Id == industryId)?.Zone ?? ZoneType.Industrial;

        /// <summary>Land zoned for a zone's companies, in company slots (see Zoned).</summary>
        public double ZonedLand(ZoneType zone, ModelParameters settings) =>
            Zoned.Get(zone) ?? Industries.Values.Where(i => ZoneOf(settings, i.IndustryId) == zone).Sum(i => i.Space);

        /// <summary>Land built on in a zone: its companies.</summary>
        public double BuiltLand(ZoneType zone, ModelParameters settings) =>
            Industries.Values.Where(i => ZoneOf(settings, i.IndustryId) == zone).Sum(i => i.Companies);

        /// <summary>Zoned land in a zone that no company uses: where new companies of that zone can open.</summary>
        public double FreeLand(ZoneType zone, ModelParameters settings) => Math.Max(0, ZonedLand(zone, settings) - BuiltLand(zone, settings));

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
        /// group), homes and zoned land are taken as they are; a city with people that reports no shops gets shops sized
        /// to its residents' spending (PeopleDynamics.SetUpShops), and land not reported is its companies x
        /// Economy.InitialSpaceRatio per zone. Other local jobs per person come from the reported jobs, or from the rule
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
            // Step 9e: what visitors bought here and residents spent away is in the reported use of the visit good; it is
            // kept apart (it is worked out again each period), so it is not taken for the city's own use.
            var visitGood = settings.Visits?.Good;
            var visits = snapshot.Visits;
            foreach (var use in city.Uses.Values)
            {
                var net = use.Good == visitGood && visits != null ? (visits.SpendingIn ?? 0) - (visits.SpendingAway ?? 0) : 0;
                var rest = Math.Max(0, (reported.TryGetValue(use.Good, out var r) ? r : 0) - net - use.ChainUse);
                use.BusinessUse = rest * settings.Economy.BusinessShareOfUse;
                use.HouseholdBaseUse = use.InitialHouseholdUse = use.HouseholdUse = rest * (1 - settings.Economy.BusinessShareOfUse);
            }

            if (snapshot.ZonedLand != null) city.Zoned = snapshot.ZonedLand.Copy();
            if (visits != null)
            {
                city.Visits = new VisitState
                {
                    DayTripsOut = visits.DayTripsOut ?? 0, OvernightStaysOut = visits.OvernightStaysOut ?? 0,
                    VisitorsIn = visits.VisitorsIn ?? 0, TouristsIn = visits.TouristsIn ?? 0,
                };
                if (visitGood != null && city.Uses.TryGetValue(visitGood, out var visited))
                {
                    visited.VisitorSpending = Math.Max(0, visits.SpendingIn ?? 0);
                    visited.SpendingAway = Math.Max(0, visits.SpendingAway ?? 0);
                }
            }

            if (snapshot.People.Count > 0)
            {
                foreach (var g in snapshot.People)
                    city.People[g.GroupId] = new GroupState { GroupId = g.GroupId, Population = g.Population ?? 0 };
                city.Housing = snapshot.Housing ?? city.TotalPopulation() * settings.People.InitialHousingRatio;
                city.ZonedHomes = snapshot.ZonedHomes ?? city.Housing * settings.People.ZonedHousingRatio;
                PeopleDynamics.SetServiceShares(city);
                GoodsDynamics.SetUpHouseholdUse(city, settings);
                PeopleDynamics.SetUpShops(city, settings);
                PeopleDynamics.SetUpLand(city, settings);
                foreach (var g in snapshot.People)
                {
                    var group = city.People[g.GroupId];
                    var population = group.Population;
                    var services = PeopleDynamics.ServiceJobs(city, settings, g.GroupId);
                    var shops = PeopleDynamics.ShopJobs(city, settings, g.GroupId);
                    var industryJobs = PeopleDynamics.IndustryJobs(city, settings, g.GroupId);
                    var perPerson = PeopleDynamics.LocalJobsPerPerson(population, industryJobs - shops, services, shops, g.Jobs, settings.People);
                    var jobs = g.Jobs ?? perPerson * population + services + industryJobs;
                    var employed = Math.Min(population, g.Employed ?? Math.Min(population, jobs));
                    group.Jobs = jobs; group.Employed = employed; group.Unemployed = population - employed;
                    group.Vacancies = Math.Max(0, jobs - employed);
                    group.LocalJobsPerPerson = perPerson; group.OtherJobs = perPerson * population;
                    group.ServiceJobs = services; group.ShopJobs = shops;
                }
                city.InitialSpending = PeopleDynamics.Spending(city, settings);
                GoodsDynamics.AnchorToStaff(city, settings);
                city.Demand = PeopleDynamics.Demand(city, settings);
                GoodsDynamics.FollowPopulation(city);
            }
            else GoodsDynamics.SetUpHouseholdUse(city, settings);
            return city;
        }

        /// <summary>A deep copy: a save, or the mod's estimate, never shares state with the live city.</summary>
        public CityModel Clone() => new CityModel
        {
            CityId = CityId, Housing = Housing, ZonedHomes = ZonedHomes, CommutersOut = CommutersOut, CommutersIn = CommutersIn,
            Zoned = Zoned.Copy(), Demand = Demand.Copy(), Visits = Visits.Copy(),
            InternalArrivals = InternalArrivals, InternalDepartures = InternalDepartures,
            InternationalArrivals = InternationalArrivals, InternationalDepartures = InternationalDepartures, InitialSpending = InitialSpending,
            RaisedDemand = new SortedDictionary<string, RaisedDemand>(RaisedDemand.ToDictionary(kv => kv.Key,
                kv => new RaisedDemand { TargetCompanies = kv.Value.TargetCompanies, DaysLeft = kv.Value.DaysLeft }), StringComparer.Ordinal),
            Industries = new SortedDictionary<string, IndustryState>(Industries.ToDictionary(kv => kv.Key, kv => new IndustryState
            {
                IndustryId = kv.Value.IndustryId, Good = kv.Value.Good, Companies = kv.Value.Companies, CapacityPerCompany = kv.Value.CapacityPerCompany,
                Space = kv.Value.Space, BaseOutput = kv.Value.BaseOutput, Output = kv.Value.Output, WantedOutput = kv.Value.WantedOutput, ReferenceInputCost = kv.Value.ReferenceInputCost,
            }), StringComparer.Ordinal),
            Uses = new SortedDictionary<string, GoodUse>(Uses.ToDictionary(kv => kv.Key, kv => new GoodUse
            {
                Good = kv.Value.Good, BusinessUse = kv.Value.BusinessUse, BusinessUsePopulation = kv.Value.BusinessUsePopulation, ChainUse = kv.Value.ChainUse, HouseholdBaseUse = kv.Value.HouseholdBaseUse,
                InitialHouseholdUse = kv.Value.InitialHouseholdUse, HouseholdUse = kv.Value.HouseholdUse, ReferencePrice = kv.Value.ReferencePrice,
                RetailUse = kv.Value.RetailUse, VisitorSpending = kv.Value.VisitorSpending, SpendingAway = kv.Value.SpendingAway,
            }), StringComparer.Ordinal),
            People = new SortedDictionary<string, GroupState>(People.ToDictionary(kv => kv.Key, kv => new GroupState
            {
                GroupId = kv.Value.GroupId, Population = kv.Value.Population, LocalJobsPerPerson = kv.Value.LocalJobsPerPerson,
                OtherJobs = kv.Value.OtherJobs, ServiceJobs = kv.Value.ServiceJobs, ShopJobs = kv.Value.ShopJobs, ServiceShare = kv.Value.ServiceShare,
                CommutersIn = kv.Value.CommutersIn, Jobs = kv.Value.Jobs,
                Employed = kv.Value.Employed, Unemployed = kv.Value.Unemployed, Vacancies = kv.Value.Vacancies,
            }), StringComparer.Ordinal),
        };

        /// <summary>The city's figures as the mod reports them, using <paramref name="template"/> for its outside
        /// connections and for which figures it knows (an unknown capacity stays unknown). Shops and offices the city has
        /// but the template does not list are added (step 9d), so they survive a save; zoned land and the estimated demand
        /// are reported when the city has people.</summary>
        public CitySnapshot ToSnapshot(CitySnapshot template, int seq, double? gameDays, ModelParameters? settings = null) => new CitySnapshot
        {
            Version = template.Version, CityId = template.CityId, Seq = seq, GameDays = gameDays,
            OutsideConnections = template.OutsideConnections.ToList(),
            Resources = Figures(template, settings),
            People = People.Values.Select(g => new GroupObservation { GroupId = g.GroupId, Population = g.Population, Employed = g.Employed, Jobs = g.Jobs }).ToList(),
            Housing = People.Count > 0 ? Housing : (double?)null,
            ZonedHomes = People.Count > 0 ? ZonedHomes : (double?)null,
            ZonedLand = People.Count > 0 && settings != null ? Land(settings) : template.ZonedLand?.Copy(),
            Demand = People.Count > 0 ? Demand.Copy() : (ZoneDemand?)null,
            Visits = People.Count > 0 ? VisitFigures() : null,
        };

        /// <summary>The city's visiting as reported (step 9e): estimates; the spending is the visit good's.</summary>
        public VisitFigures VisitFigures() => new VisitFigures
        {
            DayTripsOut = Visits.DayTripsOut, OvernightStaysOut = Visits.OvernightStaysOut, VisitorsIn = Visits.VisitorsIn, TouristsIn = Visits.TouristsIn,
            SpendingIn = Uses.Values.Sum(u => u.VisitorSpending), SpendingAway = Uses.Values.Sum(u => u.SpendingAway),
        };

        private ZoneFigures Land(ModelParameters settings)
        {
            var land = new ZoneFigures();
            foreach (ZoneType z in Enum.GetValues(typeof(ZoneType))) land.Set(z, ZonedLand(z, settings));
            return land;
        }

        /// <summary>The city's figures as the mod would report them on save (seq + 1, one more game day).</summary>
        public CitySnapshot Republish(CitySnapshot previous, ModelParameters? settings = null) => ToSnapshot(previous, previous.Seq + 1, previous.GameDays + 1, settings);

        private List<ResourceObservation> Figures(CitySnapshot previous, ModelParameters? settings)
        {
            var figures = previous.Resources.Select(r =>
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
            if (settings == null) return figures;
            // Industries the model set up or started (shops, offices, an industry a city started for its own demand) and the
            // inputs of the city's industries, not listed in the template: reported in full, so a save keeps them and the
            // region can supply the inputs.
            var inputs = Industries.Values.Where(i => i.Companies > 0)
                .SelectMany(i => settings.Industries.FirstOrDefault(d => d.Id == i.IndustryId)?.InputsPerUnit.Keys ?? Enumerable.Empty<string>());
            var added = Industries.Values.Where(i => i.Companies > 0).Select(i => i.Good).Concat(inputs.Where(g => Uses.ContainsKey(g)))
                .Distinct().Where(g => figures.All(r => r.ResourceId != g))
                .OrderBy(g => g, StringComparer.Ordinal)
                .Select(g => new ResourceObservation
                {
                    ResourceId = g, RealizedOutputPerGameDay = Output(g), InputUsePerGameDay = Use(g),
                    CapacityEstimatePerGameDay = Capacity(g), ProducerCompanyCount = (int)Math.Round(Companies(g)),
                }).ToList();
            return figures.Concat(added).OrderBy(r => r.ResourceId, StringComparer.Ordinal).ToList();
        }
    }
}
