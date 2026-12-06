using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 6: the region's people are a pool. The loaded city only takes in people the region has to spare (migrants from
/// linked cities and a trickle from abroad), people who leave it go to linked cities with homes, and workers commute.
/// Corridor: Ironvale -rail 300 km- Midway -road 60 km- Carford; Lonepeak is isolated.
/// </summary>
public class RegionPeopleTests
{
    private static PlaySession Start(Action<ModelParameters>? edit = null) => PlaySessionTests.Start("corridor", edit: edit);

    /// <summary>A business park in the loaded city: 600 more jobs and room for 1000 more people.</summary>
    private static void BusinessPark(PlaySession play)
    {
        foreach (var g in play.Game.Running!.People.Values) g.LocalJobsPerPerson += 200 / g.Population;
        play.Game.Running.Housing += 1000;
    }

    private static double RegionTotal(PlaySession play) =>
        play.Game.Running!.TotalPopulation()
        + play.Storage.ReadRegion().Cities.Where(c => c.CityId != play.Clock.Loaded).Sum(c => play.Storage.ReadEstimate(c.CityId)!.TotalPopulation());

    private static double ClosedAbroadNet(PlaySession play) =>
        play.Storage.ReadRegion().Cities.Where(c => c.CityId != play.Clock.Loaded)
            .Sum(c => play.Storage.ReadEstimate(c.CityId)!.InternationalArrivals - play.Storage.ReadEstimate(c.CityId)!.InternationalDepartures);

    /// <summary>
    /// Either way, arrivals are first counted against the migrants the linked cities offered; the rest came from outside
    /// the region. Unmodded, the game lets in far more than the region can spare, so many come from nowhere. With the
    /// limit, the loaded city only takes in what is on offer plus a small trickle from abroad.
    /// </summary>
    [Fact]
    public void With_the_limit_far_fewer_people_come_from_nowhere()
    {
        (double Arrivals, double FromAbroad, double FromMidway) Run(bool limit)
        {
            var play = Start(s => { s.Effects.ImmigrationLimit = limit; s.Effects.Commuters = false; });
            play.Load("carford");
            BusinessPark(play);
            play.Play(10);
            return (play.Game.Running!.InternationalArrivals, play.Clock.PeopleFromAbroad, play.Storage.ReadEstimate("midway")!.InternalDepartures);
        }
        var unmodded = Run(false);
        var limited = Run(true);
        Assert.True(limited.Arrivals < unmodded.Arrivals, $"limited {limited}, unmodded {unmodded}");
        Assert.True(limited.FromAbroad < 0.5 * unmodded.FromAbroad, $"limited {limited}, unmodded {unmodded}");
        Assert.True(limited.FromMidway > 0);
    }

    [Fact]
    public void Newcomers_to_the_loaded_city_leave_the_linked_cities()
    {
        var play = Start(s => s.Effects.Commuters = false);
        play.Load("carford");
        BusinessPark(play);
        play.Play(15);
        Assert.True(play.Storage.ReadEstimate("midway")!.InternalDepartures > 0);   // the linked city lost people to Carford
        Assert.Equal(0, play.Storage.ReadEstimate("lonepeak")!.InternalDepartures);  // isolated: nobody moves
    }

    [Fact]
    public void The_region_total_changes_only_through_flows_abroad()
    {
        var play = Start();
        play.Load("carford");
        BusinessPark(play);
        var start = RegionTotal(play);
        for (var day = 0; day < 30; day++)
        {
            play.Play(1);
            // Today's moves in and out of the loaded city are settled against the region tomorrow morning.
            var unsettled = play.Game.Running!.TotalPopulation() - play.Clock.LoadedPopulation.Values.Sum();
            var expected = start + ClosedAbroadNet(play) + play.Clock.PeopleFromAbroad - play.Clock.PeopleToAbroad + unsettled;
            Assert.True(Math.Abs(RegionTotal(play) - expected) <= 1e-6 * start, $"day {day}: {RegionTotal(play)} people, expected {expected}");
        }
    }

    [Fact]
    public void People_who_leave_the_loaded_city_move_to_linked_cities_with_homes()
    {
        // The loaded mill halves: jobs go, unemployment climbs past the emigration threshold and people leave. Midway is
        // linked and has free homes, so they move there instead of leaving the region.
        var play = Start(s => { s.Effects.Commuters = false; s.Game.EmigrationRate = 0.2; });
        play.Load("ironvale");
        var mill = play.Game.Running!.Industries.Values.Single(i => i.Good == "Steel");
        mill.Companies *= 0.3; mill.BaseOutput *= 0.3; mill.Output *= 0.3;
        var midway = play.Storage.ReadEstimate("midway")!;
        midway.Housing += 2000;
        play.Storage.WriteEstimate(midway);
        play.Play(20);
        Assert.True(play.Game.Running.InternationalDepartures > 0);
        Assert.True(play.Storage.ReadEstimate("midway")!.InternalArrivals > 0.8 * play.Game.Running.InternationalDepartures - 1e-6);
    }

    [Fact]
    public void Workers_commute_into_the_loaded_city_and_take_room_on_the_link()
    {
        // Carford has open jobs; Midway, 60 km away by road, has unemployed. They commute.
        var play = Start(s => s.Effects.ImmigrationLimit = true);
        play.Load("carford");
        BusinessPark(play);
        play.Play(3);
        Assert.True(play.Game.Running!.CommutersIn > 0);
        Assert.True(play.Clock.CommuterLoads.TryGetValue("mc-road-01", out var load) && load > 0);

        // Their traffic counts on the link the next day.
        var region = play.Storage.ReadRegion();
        region.Parameters.Congestion = new CongestionRule();
        var state = new RegionState(region, play.Storage.ReadCities(), play.Clock.CommuterLoads);
        Assert.Equal(load, new LandedCostEngine().Traffic(state).Links["mc-road-01"].OtherTraffic, 9);

        var off = Start(s => s.Effects.Commuters = false);
        off.Load("carford");
        BusinessPark(off);
        off.Play(3);
        Assert.Equal(0, off.Game.Running!.CommutersIn);
    }

    [Fact]
    public void An_isolated_loaded_city_only_gets_the_trickle_from_abroad()
    {
        var play = Start();
        play.Load("lonepeak");
        foreach (var g in play.Game.Running!.People.Values) g.LocalJobsPerPerson += 200 / g.Population;
        play.Game.Running.Housing += 1000;
        var game = play.Loaded!;
        play.Mod.OnDay(game);
        Assert.Empty(play.Clock.MigrantOffers);
        var vacancies = game.ReadFigures().People.Sum(g => g.Jobs!.Value - g.Employed!.Value);
        Assert.Equal(play.Settings.People.ImmigrationRate * vacancies, game.ImmigrationLimits.Values.Sum(), 6);
    }
}
