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
            new Entry("chains", "Supply chains: Greenfield grows grain, Millbrook makes it into food, Ironvale mines ore and makes it into steel, Carford is the port that buys food and steel.", Chains),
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

        private static RegionScenario Chains()
        {
            var s = new RegionScenario("chains", Desc("chains"))
                .City("carford", "Carford (port)")
                .City("greenfield", "Greenfield (farms)")
                .City("ironvale", "Ironvale (mines, steel)")
                .City("millbrook", "Millbrook (food)")
                .WorldGateway("carford", "oc-port", TransportMode.Road, 50)
                .Link("gm-road", "greenfield", "oc-road", "millbrook", "oc-road", TransportMode.Road, 40)
                .Link("mc-road", "millbrook", "oc-road", "carford", "oc-road", TransportMode.Road, 60)
                .Link("mi-road", "millbrook", "oc-road", "ironvale", "oc-road", TransportMode.Road, 120)
                .Link("ic-rail", "ironvale", "oc-rail", "carford", "oc-rail", TransportMode.Rail, 200);
            s.Manifest.Parameters = RegionDefaults.Chains();

            var carford = new SyntheticCity("carford").Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail).Gate("oc-port", TransportMode.Road)
                .Resource("Steel", 0, 900, null, 0).Resource("Food", 0, 900, null, 0).Resource("Grain", 0, 100, null, 0).Resource("Ore", 0, 0, null, 0);
            var greenfield = new SyntheticCity("greenfield").Gate("oc-road", TransportMode.Road)
                .Resource("Grain", 2000, 100, 2400, 6).Resource("Food", 0, 200, null, 0);
            var ironvale = new SyntheticCity("ironvale").Gate("oc-road", TransportMode.Road).Gate("oc-rail", TransportMode.Rail)
                .Resource("Ore", 2500, 2000, 3000, 5).Resource("Steel", 1000, 300, 1200, 4).Resource("Food", 0, 300, null, 0);
            var millbrook = new SyntheticCity("millbrook").Gate("oc-road", TransportMode.Road)
                .Resource("Food", 1500, 300, 1800, 6).Resource("Grain", 0, 1600, null, 0);
            return s.Publish(carford, greenfield, ironvale, millbrook);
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
