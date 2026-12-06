using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;
using Regions.Mod;

namespace Regions.Simulator
{
    /// <summary>One city and good after a period.</summary>
    public sealed class CityPeriod
    {
        public string CityId { get; set; } = "";
        public string ResourceId { get; set; } = "";
        public bool Frozen { get; set; }
        public double? BuyTarget { get; set; }
        public double? BuyApplied { get; set; }
        public double? SellTarget { get; set; }
        public double? SellApplied { get; set; }
        public double Output { get; set; }
        public double Use { get; set; }
        public double Capacity { get; set; }
        public double Companies { get; set; }
        // null without people
        public double? Population { get; set; }
        public double? UnemploymentRate { get; set; }
        public double? Vacancies { get; set; }
        public double? CommutersOut { get; set; }
        public double? CommutersIn { get; set; }
        /// <summary>The city's ESTIMATED demand per zone after the period (step 9d); null without people.</summary>
        public ZoneDemand? Demand { get; set; }
    }

    public sealed class PeriodRecord
    {
        public int Period { get; set; }
        /// <summary>Sorted by (CityId, ResourceId).</summary>
        public List<CityPeriod> Cities { get; set; } = new List<CityPeriod>();
        public CityPeriod Of(string city, string resource = RegionDefaults.Steel) => Cities.Single(c => c.CityId == city && c.ResourceId == resource);
    }

    /// <summary>
    /// The synthetic test bench. Each period:
    ///   1. the real engine quotes every city (targets) and SignalPlanner moves the applied prices;
    ///   2. each active city reacts to its applied prices (GoodsDynamics, then PeopleDynamics when people are attached);
    ///   3. it publishes a new snapshot, exactly as the mod would on save.
    /// The engine never knows the snapshots are synthetic. Frozen cities neither react nor publish (closed).
    /// Every number comes from the region's settings. Deterministic: no randomness, fixed order.
    /// </summary>
    public sealed class RegionSimulation
    {
        private readonly LandedCostEngine _engine = new LandedCostEngine();

        private RegionSimulation(RegionScenario scenario) => Scenario = scenario;

        public RegionScenario Scenario { get; }
        public ModelParameters Settings => Scenario.Manifest.Parameters;
        /// <summary>Each city's grouped state, by city id.</summary>
        public SortedDictionary<string, CityModel> Cities { get; } = new SortedDictionary<string, CityModel>(StringComparer.Ordinal);
        /// <summary>Closed cities: they do not react or publish, and their applied prices are frozen.</summary>
        public HashSet<string> Frozen { get; } = new HashSet<string>(StringComparer.Ordinal);
        public SignalState? Signals { get; private set; }
        public List<PeriodRecord> History { get; } = new List<PeriodRecord>();
        public bool PeopleAttached => Cities.Values.Any(c => c.People.Count > 0);

        /// <summary>Builds every city from its latest snapshot (CityModel.FromSnapshot).</summary>
        public static RegionSimulation From(RegionScenario scenario)
        {
            var sim = new RegionSimulation(scenario);
            foreach (var snapshot in scenario.LatestSnapshots)
                sim.Cities[snapshot.CityId] = CityModel.FromSnapshot(snapshot, scenario.Manifest.Parameters);
            foreach (var city in scenario.Manifest.Cities.Where(c => !sim.Cities.ContainsKey(c.CityId)))
                sim.Cities[city.CityId] = new CityModel { CityId = city.CityId };
            return sim;
        }

        public CityModel City(string city) => Cities[city];

        /// <summary>Gives every city a population: the groups' default populations, or <paramref name="population"/> by group id.</summary>
        public void AttachPeople(IReadOnlyDictionary<string, double>? population = null)
        {
            foreach (var city in Cities.Values) PeopleDynamics.Attach(city, Settings, population);
        }

        /// <summary>The industry making <paramref name="good"/> in <paramref name="city"/>.</summary>
        public IndustryState Industry(string city, string good = RegionDefaults.Steel) => Cities[city].Industries.Values.Single(i => i.Good == good);

        public void Run(int periods)
        {
            for (var i = 0; i < periods; i++) Step();
        }

        public PeriodRecord Step()
        {
            var ids = Scenario.Manifest.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var active = new HashSet<string>(ids.Where(c => !Frozen.Contains(c)), StringComparer.Ordinal);
            var state = Scenario.ToState();
            Signals = SignalPlanner.Step(Signals, state, _engine, active);

            foreach (var city in Cities.Values.Where(c => active.Contains(c.CityId)))
                GoodsDynamics.Step(city, Settings, g => Signal(city.CityId, g)?.Buy.Applied, g => Signal(city.CityId, g)?.Sell.Applied,
                                   g => ModRuntime.Sellable(_engine, state, city, g));

            if (PeopleAttached)
            {
                var traffic = _engine.Traffic(state);
                PeopleDynamics.Step(Cities.Values.Where(c => active.Contains(c.CityId)).ToList(), Scenario.Manifest, (c, g) => traffic.SalesOf(c, g));
            }

            foreach (var id in ids.Where(active.Contains))
            {
                var previous = Scenario.LatestSnapshots.FirstOrDefault(s => s.CityId == id);
                if (previous != null) Scenario.Publish(Cities[id].Republish(previous, Settings));
            }

            var record = new PeriodRecord { Period = Signals.Period };
            foreach (var city in Cities.Values)
                foreach (var good in city.Goods())
                {
                    var s = Signal(city.CityId, good);
                    record.Cities.Add(new CityPeriod
                    {
                        CityId = city.CityId, ResourceId = good, Frozen = !active.Contains(city.CityId),
                        BuyTarget = s?.Buy.Target, BuyApplied = s?.Buy.Applied, SellTarget = s?.Sell.Target, SellApplied = s?.Sell.Applied,
                        Output = city.Output(good), Use = city.Use(good), Capacity = city.Capacity(good), Companies = city.Companies(good),
                        Population = city.People.Count > 0 ? city.TotalPopulation() : (double?)null,
                        UnemploymentRate = city.People.Count > 0 ? city.UnemploymentRate() : (double?)null,
                        Vacancies = city.People.Count > 0 ? city.Vacancies() : (double?)null,
                        CommutersOut = city.People.Count > 0 ? city.CommutersOut : (double?)null,
                        CommutersIn = city.People.Count > 0 ? city.CommutersIn : (double?)null,
                        Demand = city.People.Count > 0 ? city.Demand.Copy() : null,
                    });
                }
            History.Add(record);
            return record;
        }

        public CitySignal? Signal(string city, string resource = RegionDefaults.Steel) =>
            Signals?.Signals.FirstOrDefault(x => x.CityId == city && x.ResourceId == resource);
    }
}
