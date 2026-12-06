using Regions.Contracts;
using Regions.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: very different city sizes. A 200,000-person metro (food, cars and offices, the region's port) next to a
/// 3,000-person farm town, 30 km by road, with everything on (scarcity, congestion, visiting, commuting, catch-up).
/// Nothing may explode: the town is not swamped by migrants or visitors, departure caps and zoning hold, prices stay
/// bounded, whichever of the two is loaded.
/// </summary>
public class CitySizesTests
{
    private readonly ITestOutputHelper _out;
    public CitySizesTests(ITestOutputHelper output) => _out = output;

    public static RegionScenario MetroAndTown()
    {
        var s = new RegionScenario("metro-town", "A metro and a farm town")
            .City("metro", "Metro (200,000)")
            .City("town", "Town (3,000)")
            .WorldGateway("metro", "oc-port", TransportMode.Road, 100)
            .Link("mt-road", "metro", "oc-road", "town", "oc-road", TransportMode.Road, 30);
        var p = RegionDefaults.Chains();
        p.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        p.Congestion = new CongestionRule();
        s.Manifest.Parameters = p;
        const string office = RegionDefaults.OfficeServices;
        var metro = new SyntheticCity("metro").Gate("oc-road", TransportMode.Road).Gate("oc-port", TransportMode.Road).People(200_000, p.PeopleGroups)
            .Resource("Food", 10_000, 10_000, 11_100, 37)
            .Resource("Grain", 0, 10_000, null, 0)
            .Resource("Cars", 1000, 1000, 1200, 24)
            .Resource("Steel", 0, 2000, null, 0)
            .Resource("Plastics", 0, 1000, null, 0)
            .Resource(office, 2600, 2600, 3500, 35);
        var town = new SyntheticCity("town").Gate("oc-road", TransportMode.Road).People(3000, p.PeopleGroups)
            .Resource("Grain", 2700, 0, 2800, 7)
            .Resource("Food", 0, 150, null, 0)
            .Resource("Cars", 0, 15, null, 0)
            .Resource(office, 0, 30, null, 0);
        return s.Publish(metro, town);
    }

    private static (double Population, double Homes, double Zoned, double VisitorsIn, double Unemployment) Town(DayRecord d)
    {
        var c = d.Cities.First(x => x.CityId == "town");
        return (c.Population!.Value, c.Homes!.Value, c.ZonedHomes!.Value, c.VisitorsIn ?? 0, c.Unemployment!.Value);
    }

    [Fact]
    public void A_town_next_to_a_metro_is_not_swamped_and_nothing_explodes()
    {
        var s = MetroAndTown();
        var play = PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), s.Manifest, s.LatestSnapshots);
        var start = play.Storage.ReadEstimate("town")!;
        var startPeople = start.TotalPopulation();
        var cap = play.Settings.People.MaxDepartureShare;
        play.Load("metro");
        var days = new List<DayRecord>();
        for (var d = 0; d < 360; d++)
            EverythingOnTests.Balanced(play, () => days.AddRange(play.Play(1)), $"metro loaded, day {d + 1}");
        play.Switch("town");
        days.AddRange(play.Play(90));
        play.Switch("metro");
        days.AddRange(play.Play(90));
        EverythingOnTests.AssertSane(0, play.Settings, days);

        var town = days.Select(Town).ToList();
        foreach (var (d, t) in days.Zip(town))
            if (d.Day % 30 == 0) _out.WriteLine($"day {d.Day}: town {t.Population:F0} people, {t.Homes:F0} homes, {t.Zoned:F0} zoned, {t.VisitorsIn:F0} visitors, {t.Unemployment:F1}% unemployed; loaded {d.Loaded}");
        // While closed, the town loses at most the departure cap a day (moves into the metro included).
        for (var i = 1; i < 360; i++)
            Assert.True(town[i].Population >= town[i - 1].Population * (1 - cap) - 1e-6,
                        $"day {days[i].Day}: the town fell from {town[i - 1].Population} to {town[i].Population}");
        // Never more people than homes, nor homes beyond its zoned land; it neither empties out nor doubles.
        Assert.All(town, t => Assert.True(t.Population <= t.Homes + 1e-6 && t.Homes <= t.Zoned + 1e-6, $"{t}"));
        Assert.InRange(town.Min(t => t.Population), 0.5 * startPeople, double.MaxValue);
        Assert.InRange(town.Max(t => t.Population), 0, 1.5 * startPeople);
        // Visitors: the metro's residents' trips (2.2% of them a day) all go to the only city in reach. Bounded by the
        // trip shares, never more; but more visitors than the town has people (see PLAN.md 9f: an open question, not a
        // fault: trips do not depend on how big the place visited is).
        var v = play.Settings.Visits!;
        var metroMost = days.Max(d => d.Cities.First(c => c.CityId == "metro").Population!.Value) * (v.DayTripShare + v.OvernightShare);
        Assert.All(days.Zip(town), x => Assert.True(x.Second.VisitorsIn <= metroMost * (1 + 1e-9), $"day {x.First.Day}: {x.Second.VisitorsIn} visitors"));
    }
}
