using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 7: when a city loads, it catches up on what happened while it was closed: companies leave and households move
/// out (buildings and homes stay), industries that grew get raised demand. Capped per load, spread over the first days;
/// the rest is caught up on later loads. Corridor: Ironvale has 4 steel companies; Midway 3000/2000/1000 people.
/// </summary>
public class CatchUpTests
{
    private static PlaySession Start(Action<ModelParameters>? edit = null) => PlaySessionTests.Start("corridor", edit: edit);

    /// <summary>The mod's estimate of a closed city is changed directly, as if it had evolved that way while closed.</summary>
    private static void Estimate(PlaySession play, string city, Action<CityModel> change)
    {
        var e = play.Storage.ReadEstimate(city)!;
        change(e);
        play.Storage.WriteEstimate(e);
    }

    [Fact]
    public void Companies_leave_within_the_cap_and_their_buildings_stay()
    {
        var play = Start();
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 2);   // half the mill closed while away
        var plan = play.Switch("ironvale")!;
        Assert.Equal(1, plan.CompaniesLeave["steel-mill"]);                          // 15% of 4 is under 1: at least one
        Assert.Equal(-1, plan.Remaining.Companies["steel-mill"], 9);                  // the other one waits for a later load
        var mill = play.Game.Running!.Industries["steel-mill"];
        var space = play.Game.Running.ZonedLand(ZoneType.Industrial, play.Settings);
        play.Play(3);
        Assert.Equal(3, mill.Companies, 9);
        Assert.Equal(space, play.Game.Running.ZonedLand(ZoneType.Industrial, play.Settings));   // the building stands empty: its land stays zoned
        Assert.Equal(-1, play.Clock.Outstanding["ironvale"].Companies["steel-mill"], 9);
    }

    [Fact]
    public void A_long_closed_city_catches_up_over_several_loads()
    {
        // No new companies during play (economy.minCompanyGrowth 0): only the catch-up moves the count here.
        var play = Start(s => { s.CatchUp.MaxCompanyShare = 0.25; s.Economy.MinCompanyGrowth = 0; });
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 1);   // three of four should go
        var companies = new List<double>();
        play.Switch("ironvale");
        for (var load = 0; load < 3; load++)
        {
            play.Play(3);
            companies.Add(play.Game.Running!.Industries["steel-mill"].Companies);
            play.Switch("carford");
            play.Switch("ironvale");
        }
        Assert.Equal(new[] { 3.0, 2.0, 1.0 }, companies.Select(c => Math.Round(c)));        // one a load, never all at once
    }

    [Fact]
    public void Households_move_out_within_the_cap_and_are_counted_once()
    {
        var play = Start(s => { s.Effects.Commuters = false; s.Effects.ImmigrationLimit = true; });
        play.Load("carford");
        Estimate(play, "midway", c => c.People["basic"].Population -= 1000);          // they left while Midway was closed
        var plan = play.Switch("midway")!;
        Assert.Equal(300, plan.HouseholdsLeave["basic"], 6);                          // at most 10% of 3000 per load
        var game = play.Game.Running!;
        var homes = game.Housing;
        var before = game.People["basic"].Population;
        play.Play(4);
        Assert.Equal(homes, game.Housing);                                            // homes stand empty
        // 300 moved out over the first 3 days; some had jobs, which reopened and drew newcomers back in.
        Assert.Null(play.Clock.Progress);
        Assert.InRange(before - game.People["basic"].Population, 200, 310);
        // The 300 were already counted elsewhere while Midway was closed: they are not handed to Carford again.
        Assert.True(play.Storage.ReadEstimate("carford")!.InternalArrivals < 10);

    }

    [Fact]
    public void An_industry_that_grew_gets_raised_demand_and_the_game_grows_it()
    {
        var play = Start(s => s.CatchUp.MaxCompanyShare = 0.5);
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 6);
        var plan = play.Switch("ironvale")!;
        Assert.Equal(6, plan.DemandTargets["steel-mill"], 9);                         // 4 + up to half of 4
        var mill = play.Game.Running!.Industries["steel-mill"];
        foreach (var g in play.Game.Running.People.Values) { g.LocalJobsPerPerson = Math.Max(0, g.LocalJobsPerPerson - 300 / g.Population); }    // idle workers to staff the new companies
        play.Play(30);
        Assert.True(mill.Companies > 4.5, $"companies {mill.Companies}");
        Assert.True(mill.Companies <= 6 + 1e-9);
    }

    [Fact]
    public void The_preview_shows_what_loading_will_do_and_changes_nothing()
    {
        var play = Start();
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 2);
        var preview = play.Preview("ironvale")!;
        Assert.Contains(preview.Describe(play.Settings), l => l.Contains("1 company leaves Steel mill"));
        Assert.Contains(preview.Describe(play.Settings), l => l.Contains("later loads"));
        Assert.Equal(2, play.Storage.ReadEstimate("ironvale")!.Industries["steel-mill"].Companies);
        var applied = play.Switch("ironvale")!;
        Assert.Equal(preview.Describe(play.Settings), applied.Describe(play.Settings));
    }

    [Fact]
    public void Closing_before_the_catch_up_is_done_leaves_the_rest_for_next_time()
    {
        var play = Start(s => s.CatchUp.MaxCompanyShare = 0.5);
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 2);
        play.Switch("ironvale");                                                      // 2 leave, spread over 3 days
        play.Play(1);                                                                 // 1 left on day 1
        play.Switch("carford");
        Assert.Equal(-1, play.Clock.Outstanding["ironvale"].Companies["steel-mill"], 9);
    }

    [Fact]
    public void With_catch_up_off_a_city_loads_exactly_as_saved()
    {
        var play = Start(s => s.Effects.CatchUp = false);
        play.Load("carford");
        Estimate(play, "ironvale", c => c.Industries["steel-mill"].Companies = 2);
        Assert.Null(play.Switch("ironvale"));
        play.Play(3);
        Assert.Equal(4, play.Game.Running!.Industries["steel-mill"].Companies, 9);
        Assert.Empty(play.Clock.Outstanding);
    }

    /// <summary>
    /// The region's people stay accounted for through a switch and a catch-up: everyone in the closed cities' estimates
    /// and the loaded city, plus what is still to be caught up, changes only through flows abroad.
    /// </summary>
    [Fact]
    public void People_stay_accounted_for_through_a_switch_and_a_catch_up()
    {
        var play = Start();
        play.Load("carford");
        play.Play(5);
        Estimate(play, "midway", c => { c.People["basic"].Population -= 1000; c.InternalDepartures += 1000; });
        double Accounted()
        {
            var clock = play.Clock;
            var closed = play.Storage.ReadRegion().Cities.Where(c => c.CityId != clock.Loaded).Sum(c => play.Storage.ReadEstimate(c.CityId)!.TotalPopulation());
            var loaded = play.Game.Running?.TotalPopulation() ?? 0;
            var unsettled = clock.Loaded == null ? 0 : loaded - clock.LoadedPopulation.Values.Sum();
            var stillToCome = clock.Outstanding.Values.Sum(g => g.People.Values.Sum()) + clock.OwedIn.Values.Sum()
                              - (clock.Progress?.HouseholdsLeft.Values.Sum() ?? 0);
            var abroad = play.Storage.ReadRegion().Cities.Select(c => play.Storage.ReadEstimate(c.CityId)!)
                             .Where(c => c.CityId != clock.Loaded).Sum(c => c.InternationalArrivals - c.InternationalDepartures)
                         + clock.PeopleFromAbroad - clock.PeopleToAbroad;
            return closed + loaded - unsettled + stillToCome - abroad;
        }
        var before = Accounted();
        play.Switch("midway");
        Assert.Equal(before, Accounted(), 3);
        for (var day = 0; day < 10; day++)
        {
            play.Play(1);
            Assert.True(Math.Abs(Accounted() - before) < 1e-3 * before, $"day {day}: {Accounted()} vs {before}");
        }
    }
}
