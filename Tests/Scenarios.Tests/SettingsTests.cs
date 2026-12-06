using System.Text.Json;
using System.Text.Json.Serialization;
using Regions.Contracts;
using Regions.Playground;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>Step 2: every number is a setting, and goods, industries and people groups are editable lists.</summary>
public class SettingsTests
{
    private static RegionSimulation Corridor(Action<ModelParameters>? edit = null, bool people = false)
    {
        var s = Scenarios.Build("corridor");
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        edit?.Invoke(s.Manifest.Parameters);
        var sim = RegionSimulation.From(s);
        if (people) sim.AttachPeople();
        return sim;
    }

    [Fact]
    public void The_price_step_setting_controls_how_fast_prices_move()
    {
        double FirstMove(double step)
        {
            var sim = Corridor(p => p.Prices.MaxStepFraction = step);
            sim.Run(3);
            sim.Settings.Goods.Single(g => g.Id == "Steel").WorldPrice = 300;   // a world price shock: Carford's target jumps
            sim.Run(1);
            return sim.History[^1].Of("carford").BuyApplied!.Value - sim.History[^2].Of("carford").BuyApplied!.Value;
        }
        Assert.Equal(2, FirstMove(0.02), 9);
        Assert.Equal(5, FirstMove(0.05), 9);
    }

    [Fact]
    public void Price_sensitivity_zero_means_households_do_not_cut_back()
    {
        double UseAfterShock(double sensitivity)
        {
            var sim = Corridor(p => p.Goods.Single(g => g.Id == "Steel").PriceSensitivity = sensitivity);
            sim.Run(3);
            sim.Settings.Goods.Single(g => g.Id == "Steel").WorldPrice = 300;
            sim.Run(40);
            return sim.City("carford").Use("Steel");
        }
        Assert.Equal(500, UseAfterShock(0), 6);
        var reacting = UseAfterShock(0.8);
        Assert.True(reacting < 495, $"use {reacting}");
    }

    [Fact]
    public void A_good_added_in_the_settings_is_priced_on_its_own()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("corridor"));
        model.Settings.Congestion = null; // exact freight
        model.Settings.Goods.Add(new GoodDefinition { Id = "Food", Name = "Food", ProducerPrice = 20, WorldPrice = 40, Modes = { TransportMode.Road } });
        model.Cities.Single(c => c.Id == "midway").Goods["Food"] = new PlaygroundGood { Output = 800, InputUse = 200, Capacity = 1000 };
        model.Cities.Single(c => c.Id == "carford").Goods["Food"] = new PlaygroundGood { Output = 0, InputUse = 300 };

        var a = Playground.Playground.Analyze(model);
        Assert.Empty(a.Errors);
        var food = a.Cities["carford"]["Food"].Quote!;
        var best = food.Offers[food.SelectedOfferIndex!.Value];
        Assert.Equal("midway", best.OriginCityId);
        Assert.Equal(28, best.LandedPrice!.Value, 9);                      // 20 + road 2 + 0.1 x 60
        Assert.Equal(140, a.Cities["carford"]["Steel"].Quote!.Offers.Min(o => o.LandedPrice ?? double.MaxValue), 9); // steel unaffected
        Assert.Contains(a.Markets["Food"], m => m.CityId == "midway");

        // Food travels by road only: a rail-only route would not carry it.
        model.Settings.Goods.Single(g => g.Id == "Food").Modes = new() { TransportMode.Rail };
        Assert.Equal(ExcludedReason.ModeIncompatible, Playground.Playground.Analyze(model).Cities["carford"]["Food"].Quote!.Offers.Single(o => o.OriginCityId == "midway").ExcludedReason);
    }

    [Fact]
    public void People_groups_are_a_list_not_three_fixed_groups()
    {
        var sim = Corridor(p =>
        {
            p.PeopleGroups.Add(new PeopleGroup { Id = "apprentice", Name = "Apprentices", DefaultPopulation = 500 });
            p.Industries.Single(i => i.Id == "steel-mill").JobsPerUnit["apprentice"] = 0.3;
        }, people: true);
        Assert.All(sim.Cities.Values, c => Assert.Equal(4, c.People.Count));
        Assert.Equal(6500, sim.City("midway").TotalPopulation(), 9);
        sim.Run(20);
        Assert.True(sim.City("ironvale").People["apprentice"].Jobs > sim.City("midway").People["apprentice"].Jobs); // the mill hires them
    }

    [Fact]
    public void Simulation_numbers_come_from_the_settings()
    {
        // No migration at all when the migration rates are zero.
        var still = Corridor(p => { p.People.MigrationRate = 0; p.People.MaxMigrationShare = 0; }, people: true);
        still.Industry("ironvale").Companies *= 0.5;
        still.Run(30);
        Assert.All(still.Cities.Values, c => Assert.Equal(0, c.InternalDepartures));

        // A fixed company count: no growth and no closures.
        var fixedCompanies = Corridor(p => { p.Economy.CompanyGrowth = 0; p.Economy.MinCompanyGrowth = 0; p.Economy.CompanyShrink = 0; }, people: true);
        var before = fixedCompanies.Industry("ironvale").Companies;
        fixedCompanies.Run(40);
        Assert.Equal(before, fixedCompanies.Industry("ironvale").Companies, 9);
    }

    [Fact]
    public void Bad_settings_are_reported_in_words()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("G03"));
        model.Settings.Economy.Adjustment = 2;
        model.Settings.People.MigrationRate = double.NaN;
        model.Settings.Industries.Single(i => i.Id == "steel-mill").Good = "Gold";
        model.Settings.Industries.Single(i => i.Id == "steel-mill").JobsPerUnit["robots"] = 1;
        model.Cities[0].Goods["Wood"] = new PlaygroundGood { Output = 1, InputUse = 1 };
        var problems = Playground.Playground.Analyze(model).Errors;
        Assert.Contains(problems, p => p.Contains("economy.adjustment"));
        Assert.Contains(problems, p => p.Contains("people.migrationRate"));
        Assert.Contains(problems, p => p.Contains("'Gold', which is not in the goods list"));
        Assert.Contains(problems, p => p.Contains("'robots' is not a people group"));

        model = Playground.Playground.FromScenario(Scenarios.Build("G03"));
        model.Cities[0].Goods["Wood"] = new PlaygroundGood { Output = 1, InputUse = 1 };
        Assert.Contains(Playground.Playground.Analyze(model).Errors, p => p.Contains("reports 'Wood'"));
        Assert.NotEmpty(Playground.Playground.Play(new PlayRequest { Action = "start", Model = model }).Errors);
    }

    [Fact]
    public void Settings_round_trip_through_the_region_file_and_the_web()
    {
        var settings = Playground.Playground.DefaultSettings();
        var file = Regions.Store.RegionJson.FromBytes<ModelParameters>(Regions.Store.RegionJson.ToBytes(settings));
        Assert.Equal(Regions.Store.RegionJson.ToBytes(settings), Regions.Store.RegionJson.ToBytes(file));

        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var json = JsonSerializer.Serialize(settings, web);
        Assert.Contains("\"jobsPerUnit\":{\"basic\":1.2", json);
        Assert.Equal(json, JsonSerializer.Serialize(JsonSerializer.Deserialize<ModelParameters>(json, web), web));
    }

    [Fact]
    public void Editing_a_sandbox_example_never_changes_the_built_in_scenario()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("G03"));
        model.Settings.Goods.Single(g => g.Id == "Steel").WorldPrice = 999;
        Assert.Equal(128, Scenarios.Build("G03").Manifest.Parameters.Goods.Single(g => g.Id == "Steel").WorldPrice);
    }
}
