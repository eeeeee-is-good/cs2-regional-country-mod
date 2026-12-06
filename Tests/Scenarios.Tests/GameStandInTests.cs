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
    public void The_import_effect_stays_within_its_bound_and_never_below_the_fixed_price()
    {
        var play = Start("G01", s => s.Effects.MaxPriceChange = 0.05);  // at most 5% either way of the game's 128
        play.Load("carford");
        Assert.Equal(128 * 1.05, play.Play(1)[0].Of("carford").BuyApplied!.Value, 9);
        Assert.Equal(134.4, ModRuntime.ImportEffect(500, 128, 100, 0.05)!.Value, 9);
        Assert.Equal(130, ModRuntime.ImportEffect(130, 128, 100, 0.05)!.Value, 9);
        Assert.Equal(121.6, ModRuntime.ImportEffect(0, 128, 100, 0.05)!.Value, 9);
        Assert.Null(ModRuntime.ImportEffect(128, 128, 100, 0.05));
        // Step 10 reading (CS2 1.7.0f1, V-17): the import cost is the fixed price plus a trade cost the mod rewrites, which
        // cannot be negative. So a cheap regional price lowers it, but never below the fixed price (here 100).
        Assert.Equal(107, ModRuntime.ImportEffect(107, 128, 100, 1)!.Value, 9);
        Assert.Equal(100, ModRuntime.ImportEffect(60, 128, 100, 1)!.Value, 9);
    }

    [Fact]
    public void A_cheaper_regional_price_lowers_the_import_price_down_to_the_fixed_price()
    {
        // G02: Ironvale's steel lands in Carford for less than the game's 128 (107, plus a scarcity premium: Ironvale has
        // 300 spare for Carford's 500). The game's import cost is the fixed price (100) plus a trade cost the mod can
        // rewrite (V-17), so Carford's import price comes down toward the region's, stepping MaxStepFraction a day.
        var play = Start("G02");
        play.Load("carford");
        var day = play.Play(1)[0].Of("carford");
        Assert.InRange(day.RegionBuy!.Value, 107, 127);
        Assert.InRange(day.BuyApplied!.Value, 100, 128 - 1e-6);
    }

    [Fact]
    public void The_game_s_own_import_price_rises_with_the_city_s_imports()
    {
        // Beyond game.importVolumeThreshold (2500) a day, the part of the world price above the fixed price grows with the
        // square root of the city's net imports (the shape of CS2's TradeSystem). G01: Carford imports 500 a day: 128.
        var play = Start("G01", s => s.Effects.ImportPrices = false);
        play.Load("carford");
        var game = play.Loaded!;
        Assert.Equal(128, game.DefaultImportPrice("Steel"), 9);
        game.State.Uses["Steel"].BusinessUse += 10000 - game.State.Use("Steel");   // now 10000 a day: sqrt(4) = 2
        Assert.Equal(100 + 28 * 2, game.DefaultImportPrice("Steel"), 9);
    }

    [Fact]
    public void The_export_price_is_fixed_whatever_the_region_says()
    {
        // G03: Ironvale is overloaded, so the region's price at its gate rises to 106. Before step 9c the mod could set
        // Ironvale's export price to it (and it made more). The game pays a fixed price for every export and has no
        // city-local export price (V-36 is false in CS2 1.7.0f1), so the effect changes nothing: Ironvale sells at 100
        // whether it is on or off, and the 106 is only reported.
        foreach (var exports in new[] { true, false })
        {
            var play = Start("G03", s => s.Effects.ExportPrices = exports);
            play.Load("ironvale");
            var days = play.Play(30);
            Assert.All(days, d => Assert.Equal(100, d.Of("ironvale").SellApplied!.Value, 9));
            Assert.Equal(106, days[0].Of("ironvale").RegionSell!.Value, 6);
        }
    }

    [Fact]
    public void Unmodded_the_loaded_city_fills_up_with_people_from_nowhere()
    {
        // A business park opens in Carford: 600 new jobs (about 300 left open once its own unemployed take theirs). In the
        // unmodded game, people arrive from outside to fill them fast, homes permitting.
        var play = Start("corridor", s => { s.Effects.ImmigrationLimit = false; s.Effects.Commuters = false; });
        play.Load("carford");
        foreach (var g in play.Game.Running!.People.Values) g.LocalJobsPerPerson += 200 / g.Population;
        play.Game.Running.Housing += 1000;
        play.Play(5);
        Assert.True(play.Game.Running.InternationalArrivals > 150, $"the game let in {play.Game.Running.InternationalArrivals}");
        Assert.True(play.Clock.PeopleFromAbroad > 0);                         // more than the region could spare: from nowhere
    }

    [Fact]
    public void With_every_effect_off_the_mod_sets_nothing_in_the_game()
    {
        var play = Start("G03", s => { s.Effects.ImportPrices = false; s.Effects.ExportPrices = false; s.Effects.ImmigrationLimit = false; s.Effects.Commuters = false; });
        play.Load("carford");
        var game = play.Loaded!;
        play.Mod.OnDay(game);
        Assert.Empty(game.ImportPrices);
        Assert.Empty(game.ImmigrationLimits);
        Assert.All(game.Commuters.Values, c => Assert.Equal((0.0, 0.0), c));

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
        Assert.Equal(play.Game.Running!.Output("Steel"), figures.Resources.Single(r => r.ResourceId == "Steel").RealizedOutputPerGameDay!.Value, 9);
        Assert.Equal(3, figures.People.Count);
        Assert.Equal(play.Game.Running.TotalPopulation(), figures.People.Sum(p => p.Population!.Value), 9);
        // The game's state is not the mod's estimate: the mod rebuilds its estimate from figures when the city is saved.
        play.Save();
        var estimate = play.Storage.ReadEstimate("ironvale")!;
        Assert.Equal(play.Game.Running.TotalPopulation(), estimate.TotalPopulation(), 9);
        Assert.NotSame(play.Game.Running, estimate);
    }
}
