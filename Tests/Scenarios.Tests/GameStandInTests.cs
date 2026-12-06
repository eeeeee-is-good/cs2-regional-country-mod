using Regions.Contracts;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 4: the loaded city is played by a stand-in that behaves like unmodded CS2, and the mod reaches it only through
/// IGameCity. Each effect can be switched off to compare against the unmodded game.
/// </summary>
public class GameStandInTests
{
    private static PlaySession Start(string scenario, Action<ModelParameters>? edit = null) =>
        PlaySessionTests.Start(scenario, edit: edit);

    [Fact]
    public void With_import_prices_on_the_loaded_city_pays_the_region_price_and_with_them_off_the_game_price()
    {
        // G01: Carford imports. The game's own price is the world price, 128; the region's is 128 + 12 freight = 140.
        var on = Start("G01");
        on.Load("carford");
        Assert.Equal(140, on.Play(1)[0].Of("carford").BuyApplied!.Value, 9);

        var off = Start("G01", s => s.Effects.ImportPrices = false);
        off.Load("carford");
        Assert.Equal(128, off.Play(1)[0].Of("carford").BuyApplied!.Value, 9);
    }

    [Fact]
    public void A_price_effect_never_moves_further_than_its_bound()
    {
        var play = Start("G01", s => s.Effects.MaxPriceChange = 0.05);  // at most 5% from the game's 128
        play.Load("carford");
        Assert.Equal(128 * 1.05, play.Play(1)[0].Of("carford").BuyApplied!.Value, 9);
        Assert.Equal(134.4, ModRuntime.Bound(500, 128, 0.05), 9);
        Assert.Equal(121.6, ModRuntime.Bound(0, 128, 0.05), 9);
        Assert.Equal(130, ModRuntime.Bound(130, 128, 0.05), 9);
    }

    [Fact]
    public void With_export_prices_on_a_squeezed_producer_sells_dearer_and_makes_more()
    {
        // G03: Ironvale is overloaded, so the region's price at its gate rises to 106. Unmodded, it sells at 100. Selling
        // dearer, it makes more, which then eases the shortage and its price.
        double Output(bool exports)
        {
            var play = Start("G03", s => s.Effects.ExportPrices = exports);
            play.Load("ironvale");
            var days = play.Play(30);
            Assert.Equal(exports ? 106 : 100, days[0].Of("ironvale").SellApplied!.Value, 6);
            if (exports) Assert.InRange(days[^1].Of("ironvale").SellApplied!.Value, 100, 106);
            return days[^1].Of("ironvale").Output!.Value;
        }
        Assert.True(Output(true) > Output(false) + 1);
    }

    [Fact]
    public void Unmodded_the_loaded_city_fills_up_with_people_from_nowhere()
    {
        // A business park opens in Carford: 600 new jobs (about 300 left open once its own unemployed take theirs). In the
        // game, people arrive from outside to fill them fast (homes permitting); the region's own rule lets them in far
        // more slowly. Step 6 will limit the game to the region's spare people.
        var play = Start("corridor");
        play.Load("carford");
        foreach (var g in play.Game.Running!.People.Values) g.OtherJobs += 200;
        play.Game.Running.Housing += 1000;
        var closed = play.Storage.ReadEstimate("midway")!;
        foreach (var g in closed.People.Values) g.OtherJobs += 200;
        closed.Housing += 1000;
        play.Storage.WriteEstimate(closed);
        play.Play(5);

        var loadedArrivals = play.Game.Running.InternationalArrivals;
        var closedArrivals = play.Storage.ReadEstimate("midway")!.InternationalArrivals;
        Assert.True(loadedArrivals > 150, $"the game let in {loadedArrivals}");
        Assert.True(loadedArrivals > 2 * closedArrivals, $"game {loadedArrivals} vs region {closedArrivals}");
    }

    [Fact]
    public void With_every_effect_off_the_mod_sets_nothing_in_the_game()
    {
        var play = Start("G03", s => { s.Effects.ImportPrices = false; s.Effects.ExportPrices = false; });
        play.Load("carford");
        var game = play.Loaded!;
        play.Mod.OnDay(game);
        Assert.Empty(game.ImportPrices);
        Assert.Empty(game.ExportPrices);

        var on = Start("G03");
        on.Load("carford");
        var onGame = on.Loaded!;
        on.Mod.OnDay(onGame);
        Assert.Equal(new[] { "Steel" }, onGame.ImportPrices.Keys);
    }

    [Fact]
    public void The_loaded_city_lives_in_the_game_and_the_mod_only_sees_its_figures()
    {
        var play = Start("corridor");
        play.Load("ironvale");
        play.Play(5);
        var figures = play.Loaded!.ReadFigures();
        Assert.Equal(play.Game.Running!.Output("Steel"), figures.Resources.Single().RealizedOutputPerGameDay!.Value, 9);
        Assert.Equal(3, figures.People.Count);
        Assert.Equal(play.Game.Running.TotalPopulation(), figures.People.Sum(p => p.Population!.Value), 9);
        // The game's state is not the mod's estimate: the mod rebuilds its estimate from figures when the city is saved.
        play.Save();
        var estimate = play.Storage.ReadEstimate("ironvale")!;
        Assert.Equal(play.Game.Running.TotalPopulation(), estimate.TotalPopulation(), 9);
        Assert.NotSame(play.Game.Running, estimate);
    }
}
