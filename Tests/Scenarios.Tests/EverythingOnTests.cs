using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9f: everything on together for three game years: congestion, scarcity, people, catch-up, the whole chain (raw,
/// parts, finished goods), shops and offices, visiting and tariffs (BigRegions), with a seeded random play order (a city
/// played 10 to 60 days, then a switch, sometimes a save without one) and random changes (world prices, capacity, use,
/// zoning up and down). Every day: the sanity checks of the long runs (StabilityRunTests), the people ledger (the region's
/// population changes only through flows abroad, catch-up still to come counted), no price above 20x its base, people
/// only in homes and homes only on zoned land; and the run is deterministic.
/// </summary>
public class EverythingOnTests
{
    /// <summary>The region's people as the mod accounts for them: every closed city's estimate, the loaded city as the
    /// mod last settled it (moves since then not yet settled are left out), and what catch-up still owes or takes.</summary>
    public static double Accounted(PlaySession play)
    {
        var clock = play.Clock;
        var closed = play.Storage.ReadRegion().Cities.Where(c => c.CityId != clock.Loaded).Sum(c => play.Storage.ReadEstimate(c.CityId)!.TotalPopulation());
        var loaded = play.Game.Running?.TotalPopulation() ?? 0;
        var unsettled = clock.Loaded == null ? 0 : loaded - clock.LoadedPopulation.Values.Sum();
        var stillToCome = clock.Outstanding.Values.Sum(g => g.People.Values.Sum()) + clock.OwedIn.Values.Sum()
                          - (clock.Progress?.HouseholdsLeft.Values.Sum() ?? 0);
        return closed + loaded - unsettled + stillToCome;
    }

    /// <summary>Flows abroad so far, by what records them: the clock (the loaded city's, settled) and each closed city's
    /// estimate (its own, since the estimate was made).</summary>
    public static (double Clock, Dictionary<string, double> Closed) Abroad(PlaySession play)
    {
        var clock = play.Clock;
        return (clock.PeopleFromAbroad - clock.PeopleToAbroad,
                play.Storage.ReadRegion().Cities.Where(c => c.CityId != clock.Loaded)
                    .ToDictionary(c => c.CityId, c => { var e = play.Storage.ReadEstimate(c.CityId)!; return e.InternationalArrivals - e.InternationalDepartures; }));
    }

    /// <summary>Runs <paramref name="step"/> and checks that the region's people changed only by what went abroad or came
    /// from there (cities closed before and after the step count their own flows; the clock counts the loaded city's).</summary>
    internal static void Balanced(PlaySession play, Action step, string where)
    {
        var before = Accounted(play);
        var (clockBefore, closedBefore) = Abroad(play);
        step();
        var after = Accounted(play);
        var (clockAfter, closedAfter) = Abroad(play);
        var abroad = clockAfter - clockBefore + closedAfter.Where(kv => closedBefore.ContainsKey(kv.Key)).Sum(kv => kv.Value - closedBefore[kv.Key]);
        Assert.True(Math.Abs(after - before - abroad) <= 1e-6 * Math.Max(1, before),
                    $"{where}: people went from {before:R} to {after:R}, but only {abroad:R} came from or went abroad");
    }

    private static List<DayRecord> ThreeYears(int seed, int days = 1080, Action<int, PlaySession>? check = null)
    {
        var region = BigRegions.Build(8, seed);
        var play = PlaySession.Start(new MemoryRegionStorage(), new GameSaves(), region.Manifest, region.LatestSnapshots);
        var rng = new Random(seed + 77_000);
        var ids = region.Manifest.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var goods = play.Settings.Goods.Where(g => !g.Local).Select(g => g.Id).ToList();
        var records = new List<DayRecord>();
        Balanced(play, () => play.Load(ids[rng.Next(ids.Count)]), "first load");
        while (play.Clock.Day < days)
        {
            var n = Math.Min(rng.Next(10, 61), days - play.Clock.Day);
            for (var i = 0; i < n; i++) Balanced(play, () => records.AddRange(play.Play(1)), $"seed {seed} day {play.Clock.Day + 1}");
            check?.Invoke(play.Clock.Day, play);
            if (rng.Next(3) == 0)
            {
                int Pct(int lo, int hi) => rng.Next(4) == 0 ? rng.Next(lo, hi) : 0;
                var change = new RegionChange
                {
                    Good = goods[rng.Next(goods.Count)], WorldPricePercent = rng.Next(-30, 51), CityId = ids[rng.Next(ids.Count)],
                    CapacityPercent = rng.Next(-50, 51), UsePercent = rng.Next(-30, 31), HomesPercent = Pct(-40, 41),
                    IndustryPercent = Pct(-50, 51), ExtractionPercent = Pct(-50, 51), CommercialPercent = Pct(-50, 51), OfficePercent = Pct(-50, 51),
                };
                Balanced(play, () => play.Apply(change), $"seed {seed} change on day {play.Clock.Day}");
            }
            var next = ids[rng.Next(ids.Count)];
            Balanced(play, () => { if (next == play.Clock.Loaded) play.Save(); else play.Switch(next); }, $"seed {seed} switch to {next} on day {play.Clock.Day}");
        }
        AssertSane(seed, play.Settings, records);
        return records;
    }

    internal static void AssertSane(int seed, ModelParameters settings, IReadOnlyList<DayRecord> days)
    {
        var ceiling = settings.Goods.ToDictionary(g => g.Id, g => 20 * Math.Max(g.WorldPrice, g.ProducerPrice));
        var homesBefore = new Dictionary<string, double>();
        foreach (var d in days)
            foreach (var c in d.Cities)
            {
                var where = $"seed {seed} day {d.Day} {c.CityId}/{c.Good}";
                foreach (var v in new[] { c.BuyApplied, c.BuyTarget, c.SellApplied, c.RegionBuy, c.RegionSell, c.Output, c.Use, c.Capacity, c.Companies,
                                          c.Population, c.Homes, c.ZonedHomes, c.Unemployment, c.CommutersIn, c.ShopJobs, c.ServiceJobs,
                                          c.VisitorsIn, c.TouristsIn, c.VisitorsOut })
                    Assert.True(v == null || (double.IsFinite(v.Value) && v.Value >= -1e-6), $"{where}: {v}");
                foreach (var p in new[] { c.BuyApplied, c.BuyTarget, c.SellApplied, c.RegionBuy, c.RegionSell })
                    Assert.True(p == null || p <= ceiling[c.Good], $"{where}: price {p} above 20x its base");
                Assert.True(c.Output == null || c.Output <= c.Capacity * (1 + 1e-9) + 1e-6, $"{where}: makes {c.Output} with capacity {c.Capacity}");
                Assert.True(c.Unemployment == null || c.Unemployment <= 100 + 1e-6, $"{where}: unemployment {c.Unemployment}");
                if (c.Population is double pop && c.Homes is double homes && c.ZonedHomes is double zoned)
                {
                    // People live in homes; homes are built only on zoned land (zoning less never demolishes).
                    Assert.True(pop <= homes * (1 + 1e-9) + 1e-6, $"{where}: {pop} people in {homes} homes");
                    var earlier = homesBefore.TryGetValue(c.CityId, out var h) ? h : homes;
                    Assert.True(homes <= Math.Max(earlier, zoned) * (1 + 1e-9) + 1e-6, $"{where}: homes grew to {homes} beyond zoned {zoned}");
                    homesBefore[c.CityId] = homes;
                }
            }
    }

    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 4).Select(i => new object[] { i });

    [Theory]
    [MemberData(nameof(Seeds))]
    [Trait("Category", "Long")]
    public void Three_years_with_everything_on_stay_sane_and_the_people_add_up(int seed) => ThreeYears(seed);

    [Fact]
    public void Everything_on_is_deterministic()
    {
        string Run() => string.Join("\n", ThreeYears(5, days: 150).Select(d => System.Text.Encoding.UTF8.GetString(Regions.Store.RegionJson.ToBytes(d))));
        Assert.Equal(Run(), Run());
    }
}
