using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Simulator
{
    /// <summary>
    /// Named example regions. Every scenario quotes Steel delivered to "carford". Numbers are test values.
    /// Expected outcomes are asserted in Tests/Scenarios.Tests, not here.
    /// </summary>
    public static class Scenarios
    {
        public const string Destination = "carford";
        public const string Resource = "Steel";

        public sealed class Entry
        {
            public Entry(string name, string description, Func<RegionScenario> build) { Name = name; Description = description; Build = build; }
            public string Name { get; }
            public string Description { get; }
            public Func<RegionScenario> Build { get; }
        }

        public static IReadOnlyList<Entry> All { get; } = new List<Entry>
        {
            new Entry("G01", "Two cities, no link: the producer has no influence; Carford falls back to the world market (140).", G01),
            new Entry("G02", "Two cities, 50 km road: Ironvale steel lands at 107 and beats the world (140).", G02),
            new Entry("G03", "Road vs rail over 400 km: road 142, rail 134, world 140. Rail wins.", G03),
            new Entry("G04", "Import tariff of 10% on steel: world steel rises from 140 to 152.80, so Ironvale's 400 km road offer (142) wins. Domestic offers pay no customs.", G04),
            new Entry("G10", "Edge cases: zero and huge distances, a mode with no cost, one-way links and a cycle. No NaN, no infinite loop.", G10),
            new Entry("corridor", "Steel from Ironvale reaches Carford through the transit city Midway (rail then road). Lonepeak is cut off.", Corridor),
            new Entry("chains", "Supply chains, raw to part to finished: Greenfield grows grain and Millbrook makes food; Ironvale mines ore and makes steel; Petrolia pumps oil and makes plastics; Carford, the port, makes cars from steel and plastics. Everyone buys food and cars. Every city has shops and city services; Carford and Ironvale have offices, whose office services every factory and household uses a little (weightless: no freight, no traffic).", Chains),
        };

        private static string Desc(string name) => All.First(e => e.Name == name).Description;

        public static RegionScenario Build(string name) =>
            (All.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase))
             ?? throw new ArgumentException($"unknown scenario '{name}'. Known: {string.Join(", ", All.Select(e => e.Name))}")).Build();

        // Ironvale: steel producer with road and rail gates on its east side. Surplus 300/day.
        public static SyntheticCity Ironvale() => new SyntheticCity("ironvale")
            .Gate("oc-road-east-01", TransportMode.Road)
            .Gate("oc-rail-east-01", TransportMode.Rail)
            .Utility("oc-power-north-01", ConnectionKind.Electricity)
            .Resource("Steel", output: 1000, inputUse: 700, capacity: 1200, producerCompanyCount: 4);

        // Carford: steel consumer with west gates toward Ironvale and a southern road gate to the world.
        public static SyntheticCity Carford() => new SyntheticCity("carford")
            .Gate("oc-road-west-01", TransportMode.Road)
            .Gate("oc-rail-west-01", TransportMode.Rail)
            .Gate("oc-road-south-01", TransportMode.Road)
            .Resource("Steel", output: 0, inputUse: 500, capacity: null, producerCompanyCount: 0);

        private static RegionScenario TwoCities(string name, string description)
        {
            var s = new RegionScenario(name, description)
                .City("carford", "Carford (consumer)")
                .City("ironvale", "Ironvale (producer)")
                .WorldGateway("carford", "oc-road-south-01", TransportMode.Road, 100);
            return s.Publish(Ironvale(), Carford());
        }

        private static RegionScenario G01() => TwoCities("G01", Desc("G01"));

        private static RegionScenario G02() => TwoCities("G02", Desc("G02"))
            .Link("ic-road-01", "ironvale", "oc-road-east-01", "carford", "oc-road-west-01", TransportMode.Road, 50);

        private static RegionScenario G03() => TwoCities("G03", Desc("G03"))
            .Link("ic-rail-01", "ironvale", "oc-rail-east-01", "carford", "oc-rail-west-01", TransportMode.Rail, 400)
            .Link("ic-road-01", "ironvale", "oc-road-east-01", "carford", "oc-road-west-01", TransportMode.Road, 400);

        private static RegionScenario G04() => TwoCities("G04", Desc("G04"))
            .Link("ic-road-01", "ironvale", "oc-road-east-01", "carford", "oc-road-west-01", TransportMode.Road, 400)
            .ImportTariff("Steel", adValoremPercent: 10);

        private static RegionScenario G10()
        {
            var s = new RegionScenario("G10", Desc("G10"))
                .City("carford", "Carford (consumer)")
                .City("ironvale", "Ironvale (producer)")
                .City("loopton", "Loopton (cycle)")
                .City("farreach", "Farreach (very far)")
                .WorldGateway("carford", "oc-road-south-01", TransportMode.Road, 0)
                // Cycle ironvale -> loopton -> carford -> loopton, zero-length road links.
                .Link("e01-zero", "ironvale", "oc-road-east-01", "loopton", "oc-road-1", TransportMode.Road, 0)
                .Link("e02-zero", "loopton", "oc-road-2", "carford", "oc-road-west-01", TransportMode.Road, 0)
                // One-way rail into ironvale only: cannot carry steel out of ironvale.
                .Link("e03-oneway", "carford", "oc-rail-west-01", "ironvale", "oc-rail-east-01", TransportMode.Rail, 10, bidirectional: false)
                // Air has no ModeCost in the parameters: never usable.
                .Link("e04-air", "farreach", "oc-air-1", "carford", "oc-road-west-01", TransportMode.Air, 10)
                // Huge but finite distance.
                .Link("e05-huge", "farreach", "oc-rail-1", "loopton", "oc-rail-1", TransportMode.Rail, 1e9);

            var loopton = new SyntheticCity("loopton")
                .Gate("oc-road-1", TransportMode.Road).Gate("oc-road-2", TransportMode.Road).Gate("oc-rail-1", TransportMode.Rail);
            var farreach = new SyntheticCity("farreach")
                .Gate("oc-air-1", TransportMode.Air).Gate("oc-rail-1", TransportMode.Rail)
                .Resource("Steel", output: 5000, inputUse: 0, capacity: 5000, producerCompanyCount: 9);
            return s.Publish(Ironvale(), Carford(), loopton, farreach);
        }

        /// <summary>
        /// Step 9c: five cities and three-step chains. Greenfield grows grain, Millbrook makes it into food, Ironvale mines
        /// ore and makes steel, Petrolia pumps oil and makes plastics, and Carford, the port and the biggest city, makes
        /// cars from steel and plastics. Everyone buys food and cars (0.05 food and 0.005 cars per person per day). At day 0
        /// each good is made exactly as fast as the region uses it, every factory can be staffed, and prices are the
        /// producer prices (plus freight for buyers); nothing is exported until something changes. The world market is
        /// 400 km by road from Carford (42 freight), so imports are dear and exports fetch less than the region pays.
        /// Step 9d: every city gets shops sized to its residents' spending and city services per home (defaults); Carford
        /// (7 offices) and Ironvale (3) make office services, 745.5 a day, exactly what the region uses: households 0.01
        /// per person and the factories' inputs (cars 0.4, steel and plastics 0.05, food 0.02 per unit). The offices work
        /// at under 80% of their capacity, so office demand starts at 0, and they can be staffed.
        /// Each city's industrial land is what its factories use, with no free lots: with free industrial land a city would
        /// start the industries it imports from (PeopleDynamics.StartIndustries), so the example would not stay balanced.
        /// Zone industrial land ("Make a change now") to watch that happen.
        /// </summary>
        private static RegionScenario Chains()
        {
            var s = new RegionScenario("chains", Desc("chains"))
                .City("carford", "Carford (port, cars)")
                .City("greenfield", "Greenfield (farms)")
                .City("ironvale", "Ironvale (ore, steel)")
                .City("millbrook", "Millbrook (food)")
                .City("petrolia", "Petrolia (oil, plastics)")
                .WorldGateway("carford", "oc-port", TransportMode.Road, 400)
                .Link("gm-road", "greenfield", "oc-road", "millbrook", "oc-road", TransportMode.Road, 40, capacityPerDay: 4000)
                .Link("mc-road", "millbrook", "oc-road", "carford", "oc-road", TransportMode.Road, 60, capacityPerDay: 3000)
                .Link("mi-road", "millbrook", "oc-road", "ironvale", "oc-road", TransportMode.Road, 120)
                .Link("ic-rail", "ironvale", "oc-rail", "carford", "oc-rail", TransportMode.Rail, 200)
                .Link("pc-road", "petrolia", "oc-road", "carford", "oc-road", TransportMode.Road, 80);
            var p = RegionDefaults.Chains();
            s.Manifest.Parameters = p;

            // Households use food and cars per person (goods' householdUsePerPerson); a city reports the goods it uses, and
            // its reported use is its factories' inputs, then households, then other businesses (here: steel for building).
            var land = new Dictionary<string, double>();
            SyntheticCity City(string id, double people, params (string Good, double Output, double Use, double? Capacity, int Companies)[] goods)
            {
                var c = new SyntheticCity(id).Gate("oc-road", TransportMode.Road).People(people, p.PeopleGroups);
                if (id == "carford" || id == "ironvale") c.Gate("oc-rail", TransportMode.Rail);
                if (id == "carford") c.Gate("oc-port", TransportMode.Road);
                foreach (var g in goods) c.Resource(g.Good, g.Output, g.Use, g.Capacity, g.Companies);
                var industrial = goods.Where(g => p.Industries.Any(i => i.Good == g.Good && i.Zone == ZoneType.Industrial)).Sum(g => g.Companies);
                land[id] = industrial;
                return c;
            }
            const string office = RegionDefaults.OfficeServices;
            var cities = new[]
            {
                City("carford", 20000, ("Cars", 270, 100, 300, 6), ("Steel", 0, 580, null, 0), ("Plastics", 0, 270, null, 0), ("Food", 0, 1000, null, 0),
                     (office, 545, 308, 700, 7)),
                City("greenfield", 8000, ("Grain", 2700, 0, 2800, 7), ("Food", 0, 400, null, 0), ("Cars", 0, 40, null, 0), (office, 0, 80, null, 0)),
                City("ironvale", 10000, ("Ore", 1200, 1200, 1400, 3), ("Steel", 600, 20, 700, 3), ("Food", 0, 500, null, 0), ("Cars", 0, 50, null, 0),
                     (office, 200.5, 130, 260, 3)),
                City("millbrook", 10000, ("Food", 2700, 500, 3000, 10), ("Grain", 0, 2700, null, 0), ("Cars", 0, 50, null, 0), (office, 0, 154, null, 0)),
                City("petrolia", 6000, ("Oil", 405, 405, 480, 1), ("Plastics", 270, 0, 300, 1), ("Food", 0, 300, null, 0), ("Cars", 0, 30, null, 0),
                     (office, 0, 73.5, null, 0)),
            };
            foreach (var c in cities)
            {
                var snapshot = c.Capture();
                snapshot.ZonedLand = new ZoneFigures { Industrial = land[c.CityId] };
                s.Publish(snapshot);
            }
            return s;
        }

        private static RegionScenario Corridor()
        {
            var s = new RegionScenario("corridor", Desc("corridor"))
                .City("carford", "Carford (consumer)")
                .City("ironvale", "Ironvale (producer)")
                .City("lonepeak", "Lonepeak (isolated)")
                .City("midway", "Midway (transit)")
                .WorldGateway("carford", "oc-road-south-01", TransportMode.Road, 100)
                .Link("im-rail-01", "ironvale", "oc-rail-east-01", "midway", "oc-rail-west-01", TransportMode.Rail, 300)
                .Link("mc-road-01", "midway", "oc-road-east-01", "carford", "oc-road-west-01", TransportMode.Road, 60);

            var midway = new SyntheticCity("midway")
                .Gate("oc-rail-west-01", TransportMode.Rail).Gate("oc-road-east-01", TransportMode.Road);
            var lonepeak = new SyntheticCity("lonepeak")
                .Gate("oc-road-north-01", TransportMode.Road)
                .Resource("Steel", output: 5000, inputUse: 100, capacity: 6000, producerCompanyCount: 12);
            return s.Publish(Ironvale(), Carford(), midway, lonepeak);
        }
    }
}
