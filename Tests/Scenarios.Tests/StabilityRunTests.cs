using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9: long runs. Random regions with supply chains, random settings and a random play order (load a city, play
/// some days, sometimes make a change, switch) for about a year of in-game days. Nothing may become negative, infinite
/// or run away; the region's people may not vanish or multiply; and with one city loaded throughout, swings in prices
/// may not grow.
/// </summary>
public class StabilityRunTests
{
    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 30).Select(i => new object[] { i });

    /// <summary>Step 9c: random regions with three-step chains and people (RandomStagedChainRegions).</summary>
    public static IEnumerable<object[]> StagedSeeds() => Enumerable.Range(0, 20).Select(i => new object[] { i });

    private static PlaySession Start(int seed) => Start(RandomChainRegions.Build, seed);

    private static PlaySession Start(Func<int, RegionScenario> build, int seed) =>
        PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), build(seed).Manifest, build(seed).LatestSnapshots);

    private static double RegionPopulation(PlaySession play) =>
        (play.Game.Running?.TotalPopulation() ?? 0)
        + play.Storage.ReadRegion().Cities.Where(c => c.CityId != play.Clock.Loaded).Sum(c => play.Storage.ReadEstimate(c.CityId)!.TotalPopulation());

    private static void AssertSane(int seed, ModelParameters settings, IEnumerable<DayRecord> days)
    {
        var ceiling = settings.Goods.ToDictionary(g => g.Id, g => 20 * Math.Max(g.WorldPrice, g.ProducerPrice));
        foreach (var d in days)
            foreach (var c in d.Cities)
            {
                foreach (var v in new[] { c.BuyApplied, c.BuyTarget, c.SellApplied, c.Output, c.Use, c.Capacity, c.Companies, c.Population, c.Unemployment, c.CommutersIn })
                    Assert.True(v == null || (double.IsFinite(v.Value) && v.Value >= -1e-6), $"seed {seed} day {d.Day}: {c.CityId}/{c.Good} has {v}");
                foreach (var p in new[] { c.BuyApplied, c.BuyTarget, c.SellApplied })
                    Assert.True(p == null || p <= ceiling[c.Good], $"seed {seed} day {d.Day}: {c.CityId}/{c.Good} price {p} ran away");
                Assert.True(c.Output == null || c.Output <= c.Capacity + 1e-6, $"seed {seed} day {d.Day}: {c.CityId}/{c.Good} makes {c.Output} with capacity {c.Capacity}");
                Assert.True(c.Unemployment == null || c.Unemployment <= 100 + 1e-6, $"seed {seed} day {d.Day}: unemployment {c.Unemployment}");
            }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void A_year_of_random_play_stays_sane(int seed) => YearOfRandomPlay(RandomChainRegions.Build, seed);

    [Theory]
    [MemberData(nameof(StagedSeeds))]
    public void A_year_of_random_play_stays_sane_with_three_step_chains(int seed) => YearOfRandomPlay(RandomStagedChainRegions.Build, seed);

    private static void YearOfRandomPlay(Func<int, RegionScenario> build, int seed)
    {
        var play = Start(build, seed);
        var rng = new Random(seed + 50_000);
        var ids = play.Storage.ReadRegion().Cities.Select(c => c.CityId).ToList();
        var goods = play.Settings.Goods.Select(g => g.Id).ToList();
        play.Load(ids[rng.Next(ids.Count)]);
        var start = RegionPopulation(play);
        var days = new List<DayRecord>();
        while (play.Clock.Day < 360)
        {
            days.AddRange(play.Play(rng.Next(10, 61)));
            if (rng.Next(3) == 0)
                play.Apply(new RegionChange
                {
                    Good = goods[rng.Next(goods.Count)], WorldPricePercent = rng.Next(-40, 61),
                    CityId = ids[rng.Next(ids.Count)], CapacityPercent = rng.Next(-50, 51), UsePercent = rng.Next(-40, 41),
                });
            var next = ids[rng.Next(ids.Count)];
            if (next == play.Clock.Loaded) play.Save(); else play.Switch(next);
        }
        AssertSane(seed, play.Settings, days);
        var population = RegionPopulation(play);
        Assert.InRange(population, 0.5 * start, 2 * start);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void With_one_city_loaded_swings_never_grow(int seed) => OneCityLoaded(RandomChainRegions.Build, seed);

    [Theory]
    [MemberData(nameof(StagedSeeds))]
    public void With_one_city_loaded_swings_never_grow_with_three_step_chains(int seed) => OneCityLoaded(RandomStagedChainRegions.Build, seed);

    private static void OneCityLoaded(Func<int, RegionScenario> build, int seed)
    {
        var play = Start(build, seed);
        play.Load("c0");
        var days = play.Play(400);
        AssertSane(seed, play.Settings, days);
        foreach (var key in days[^1].Cities.Select(c => (c.CityId, c.Good)))
        {
            var series = days.Select(d => d.Cities.FirstOrDefault(c => c.CityId == key.CityId && c.Good == key.Good)?.BuyApplied)
                             .Where(v => v != null).Select(v => v!.Value).ToArray();
            if (series.Length < 400) continue;
            double Swing(int from, int to) => series[from..to].Max() - series[from..to].Min();
            var level = series.Average();
            var step = play.Settings.Prices.MaxStepFraction * play.Settings.Goods.Single(g => g.Id == key.Good).ProducerPrice;
            // Growing means larger than anything seen before. Congested regions keep a small, steady jitter (the traffic
            // solver settles flows only approximately each day); that is bounded, and allowed: up to one price step
            // either way around a level. (Seed 4, since step 9b: c1 grows to its zoned homes by day ~80, and from day
            // ~300 its grain price flickers one step up and down, 1.21 from top to bottom, unchanged to day 1000.)
            var earlier = Math.Max(Swing(100, 200), Math.Max(Swing(200, 300), 0));
            // (Seed 19, Food in c2, since the 9b drain fix: the price sits at 282-285.6 with the target dipping now and
            // then; over 1,000 days the swing never exceeds about 1% of the price. Hence 1% of the level.)
            Assert.True(Swing(300, 400) <= earlier + Math.Max(0.01 * level, 2 * step + 1e-9),
                        $"seed {seed} {key}: swing grew from at most {earlier} to {Swing(300, 400)}");
        }
    }

    /// <summary>Step 9b: the one-industry towns (every other seed) start with an industry that needs far more workers than
    /// they have. It makes what it can staff and sell; the town neither empties out nor outgrows its zoned land.</summary>
    [Theory]
    [MemberData(nameof(Seeds))]
    public void One_industry_towns_neither_empty_out_nor_run_away(int seed)
    {
        var play = Start(seed);
        var town = play.Storage.ReadRegion().Cities.Select(c => c.CityId).FirstOrDefault(id => play.Storage.ReadRegion().Cities.Single(c => c.CityId == id).DisplayName.Contains("one industry"));
        if (town == null) return;
        var start = play.Storage.ReadEstimate(town)!.TotalPopulation();
        play.Load("c0");
        var days = play.Play(360);
        AssertSane(seed, play.Settings, days);
        var end = play.Storage.ReadEstimate(town)!;
        Assert.True(end.TotalPopulation() >= 0.4 * start, $"seed {seed}: {town} fell from {start} to {end.TotalPopulation()}");
        Assert.True(end.TotalPopulation() <= end.Housing + 1e-6 && end.Housing <= end.ZonedHomes + 1e-6, $"seed {seed}: {town} outgrew its land");
    }

    [Fact]
    public void Long_runs_are_deterministic()
    {
        string Run()
        {
            var play = Start(7);
            play.Load("c0");
            var a = play.Play(60);
            play.Switch("c1");
            var b = play.Play(60);
            return string.Join("|", a.Concat(b).SelectMany(d => d.Cities).Select(c => $"{c.BuyApplied:R}:{c.Output:R}:{c.Population:R}"));
        }
        Assert.Equal(Run(), Run());
    }
}
