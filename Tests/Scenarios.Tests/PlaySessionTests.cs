using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>Step 3: time and play sessions. One city is loaded and played day by day; the others move on as estimates.</summary>
public class PlaySessionTests
{
    internal static PlaySession Start(string scenario, IRegionStorage? storage = null, Action<ModelParameters>? edit = null)
    {
        var s = Scenarios.Build(scenario);
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        edit?.Invoke(s.Manifest.Parameters);
        return PlaySession.Start(storage ?? new MemoryRegionStorage(), new GameSaves(), s.Manifest, s.LatestSnapshots);
    }

    [Fact]
    public void A_new_region_starts_on_day_zero_with_a_save_and_an_estimate_per_city()
    {
        var play = Start("corridor");
        Assert.Equal(0, play.Clock.Day);
        Assert.Null(play.Clock.Loaded);
        Assert.Equal(new[] { "carford", "ironvale", "lonepeak", "midway" }, play.Game.Saves.Keys);
        Assert.All(play.Game.Saves.Values, s => Assert.Equal(0, s.Day));
        Assert.All(play.Storage.ReadCities(), c => Assert.Equal(1, c.Seq));
        Assert.Equal(6000, play.Storage.ReadEstimate("midway")!.TotalPopulation(), 9);   // the groups' default populations
        Assert.Throws<InvalidOperationException>(() => play.Play(1));                // nothing loaded yet
    }

    [Fact]
    public void Playing_moves_the_clock_one_day_at_a_time_and_only_one_city_is_loaded()
    {
        var play = Start("corridor");
        play.Load("carford");
        var days = play.Play(10);
        Assert.Equal(Enumerable.Range(1, 10), days.Select(d => d.Day));
        Assert.All(days, d => Assert.Equal("carford", d.Loaded));
        Assert.True(days[^1].Of("carford").Loaded);
        Assert.False(days[^1].Of("ironvale").Loaded);
        Assert.Equal(10, play.Clock.Day);
        Assert.Throws<InvalidOperationException>(() => play.Load("ironvale"));      // close or switch first
    }

    [Fact]
    public void Saving_writes_the_game_save_and_publishes_the_figures()
    {
        var play = Start("corridor");
        play.Load("ironvale");
        play.Play(7);
        play.Save();
        Assert.Equal(7, play.Game.Saves["ironvale"].Day);
        var published = play.Storage.ReadCities().Single(c => c.CityId == "ironvale");
        Assert.Equal((2, 7.0), (published.Seq, published.GameDays!.Value));
        Assert.Equal(play.Game.Running!.Output("Steel"), published.Resources.Single(r => r.ResourceId == "Steel").RealizedOutputPerGameDay!.Value, 9);
        Assert.Equal(1, play.Storage.ReadCities().Single(c => c.CityId == "carford").Seq);   // others publish only when played
    }

    [Fact]
    public void Switching_saves_closes_and_loads()
    {
        var play = Start("corridor");
        play.Load("ironvale");
        play.Play(5);
        play.Switch("carford");
        Assert.Equal(("carford", 5, 5), (play.Clock.Loaded, play.Clock.LoadedSince, play.Clock.Day));
        Assert.Equal(5, play.Game.Saves["ironvale"].Day);
        Assert.Equal("carford", play.Game.Running!.CityId);
        play.Play(3);
        Assert.Equal(8, play.Clock.Day);
    }

    [Fact]
    public void Closing_without_saving_loses_the_days_played_in_that_city()
    {
        var play = Start("corridor");
        play.Load("ironvale");
        var saved = play.Game.Saves["ironvale"].City.Industries.Values.Single(i => i.Good == "Steel").Output;
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", CapacityPercent = -50 });
        play.Play(20);
        play.Close(save: false);
        Assert.Null(play.Clock.Loaded);
        Assert.Equal(saved, play.Game.Saves["ironvale"].City.Industries.Values.Single(i => i.Good == "Steel").Output);
        Assert.Equal(saved, play.Storage.ReadEstimate("ironvale")!.Industries.Values.Single(i => i.Good == "Steel").Output);
        Assert.Equal(20, play.Clock.Day);                                       // the region's time still passed
    }

    [Fact]
    public void Closed_cities_move_on_with_the_region()
    {
        // G01: Carford has no regional supplier and imports at 140. Ironvale is played; the world price of steel rises
        // 50%. Carford is closed, but its estimate keeps reacting: its applied price climbs and its households buy less.
        var play = Start("G01");
        play.Load("ironvale");
        play.Play(5);
        var useBefore = play.Storage.ReadEstimate("carford")!.Use("Steel");
        play.Apply(new RegionChange { Good = "Steel", WorldPricePercent = 50 });
        var days = play.Play(40);
        var carford = days.Select(d => d.Of("carford").BuyApplied!.Value).ToArray();
        Assert.Equal(204, carford[^1], 9);                             // 192 + 12 freight, reached at 2 a period
        Assert.All(carford.Zip(carford.Skip(1)), p => Assert.InRange(p.Second - p.First, -1e-9, 2 + 1e-9));
        Assert.True(play.Storage.ReadEstimate("carford")!.Use("Steel") < useBefore);
        Assert.Equal(1, play.Storage.ReadCities().Single(c => c.CityId == "carford").Seq);   // still nothing published
    }

    [Fact]
    public void A_change_to_a_closed_city_goes_into_the_estimate_not_its_save()
    {
        var play = Start("corridor");
        play.Load("carford");
        var saved = play.Game.Saves["ironvale"].City.Capacity("Steel");
        play.Apply(new RegionChange { Good = "Steel", CityId = "ironvale", CapacityPercent = -30 });
        Assert.Equal(saved * 0.7, play.Storage.ReadEstimate("ironvale")!.Capacity("Steel"), 9);
        Assert.Equal(saved, play.Game.Saves["ironvale"].City.Capacity("Steel"), 9);
    }

    [Fact]
    public void An_older_snapshot_never_replaces_a_newer_one()
    {
        var play = Start("G03");
        var first = play.Storage.ReadCities().Single(c => c.CityId == "ironvale");
        Assert.Throws<ArgumentException>(() => play.Storage.WriteCity(first));
    }

    [Fact]
    public void Sessions_are_deterministic()
    {
        string Run()
        {
            var play = Start("corridor");
            play.Load("ironvale"); play.Play(15);
            play.Switch("carford"); play.Play(15);
            play.Switch("midway"); var last = play.Play(10);
            return string.Join("|", last.SelectMany(d => d.Cities).Select(c => $"{c.CityId}:{c.BuyApplied:R}:{c.Output:R}:{c.Population:R}"));
        }
        Assert.Equal(Run(), Run());
    }

    /// <summary>Long sessions with switching stay bounded: no negative or runaway numbers.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Long_sessions_with_switching_stay_bounded(int seed)
    {
        var region = RandomRegions.Build(seed);
        region.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        region.Manifest.Parameters.Congestion = new CongestionRule();
        foreach (var c in region.Manifest.Parameters.ModeCosts) c.CapacityPerDay = 300;   // busy roads
        var play = PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), region.Manifest, region.LatestSnapshots);
        var rng = new Random(seed);
        var ids = region.Manifest.Cities.Select(c => c.CityId).ToList();
        play.Load(ids[0]);
        var days = new List<DayRecord>();
        for (var round = 0; round < 10; round++)
        {
            days.AddRange(play.Play(20));
            play.Switch(ids[rng.Next(ids.Count)] is var next && next != play.Clock.Loaded ? next : ids[(ids.IndexOf(next) + 1) % ids.Count]);
        }
        foreach (var c in days.SelectMany(d => d.Cities))
            foreach (var v in new[] { c.BuyApplied, c.SellApplied, c.Output, c.Use, c.Capacity, c.Companies, c.Population })
                Assert.True(v == null || (double.IsFinite(v.Value) && v.Value >= -1e-9), $"seed {seed}: {c.CityId} has {v}");
    }
}
