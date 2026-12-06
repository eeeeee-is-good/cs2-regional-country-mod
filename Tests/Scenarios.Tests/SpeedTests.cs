using System.Diagnostics;
using Regions.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: how long one played day takes in a big region (15 and 20 cities, every good, scarcity, congestion, visiting
/// and a tariff on). The bound is a smoke bound, generous on purpose (a slow test machine must not fail it): a day must
/// take under 2 seconds. The measured times are printed. Only this test reads the clock; the model never does.
/// </summary>
public class SpeedTests
{
    private readonly ITestOutputHelper _out;
    public SpeedTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(15)]
    [InlineData(20)]
    public void One_played_day_in_a_big_region_takes_well_under_two_seconds(int cities)
    {
        var region = BigRegions.Build(cities, seed: 1);
        var play = PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), region.Manifest, region.LatestSnapshots);
        play.Load("c00");
        play.Play(2);                                         // warm up (JIT)
        const int days = 5;
        var watch = Stopwatch.StartNew();
        var records = play.Play(days);
        watch.Stop();
        var perDay = watch.Elapsed.TotalMilliseconds / days;
        _out.WriteLine($"{cities} cities, {play.Settings.Goods.Count} goods: {perDay:F0} ms per played day ({records[^1].Cities.Count} city-goods a day)");
        Assert.True(perDay < 2000, $"{cities} cities: {perDay:F0} ms per day");
    }
}
