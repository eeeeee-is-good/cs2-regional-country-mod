using System.Text.Json;
using System.Text.Json.Serialization;
using Regions.Contracts;
using Regions.Engine;
using Regions.Playground;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

/// <summary>The sandbox must show exactly what the engine computes: it is a view, not a second pricing model.</summary>
public class PlaygroundTests
{
    public static IEnumerable<object[]> Names() => Simulator.Scenarios.All.Select(e => new object[] { e.Name });

    [Theory]
    [MemberData(nameof(Names))]
    public void Sandbox_gives_the_same_prices_as_the_engine_for_every_scenario(string name)
    {
        var scenario = Simulator.Scenarios.Build(name);
        // The sandbox opens examples with its default scarcity and congestion rules on; compare against the engine with the same.
        scenario.Manifest.Parameters.Scarcity ??= Playground.Playground.DefaultSettings().Scarcity;
        scenario.Manifest.Parameters.Congestion ??= Playground.Playground.DefaultSettings().Congestion;
        var direct = scenario.ToState();
        var model = Playground.Playground.FromScenario(Simulator.Scenarios.Build(name));
        var analysis = Playground.Playground.Analyze(model);

        Assert.Empty(analysis.Errors);
        var engine = new LandedCostEngine();
        foreach (var city in direct.Manifest.Cities)
        {
            var expected = engine.Quote(direct, new QuoteRequest { DestCityId = city.CityId, ResourceId = "Steel" });
            var actual = analysis.Cities[city.CityId]["Steel"].Quote!;
            Assert.Equal(expected.SelectedOfferIndex, actual.SelectedOfferIndex);
            Assert.Equal(Prices(expected), Prices(actual));
        }
    }

    private static string Prices(QuoteResult q) =>
        string.Join("|", q.Offers.Select(o => $"{o.OriginKind}:{o.OriginCityId}:{o.Eligible}:{o.ExcludedReason}:{o.LandedPrice:R}:{o.ScarcityPremium:R}:{o.Tariff:R}:{o.Path.Count}"));

    [Fact]
    public void Markets_are_reported_and_json_safe()
    {
        var model = Playground.Playground.FromScenario(Simulator.Scenarios.Build("G03"));
        var a = Playground.Playground.Analyze(model);
        var ironvale = Assert.Single(a.Markets["Steel"]);
        Assert.Equal("ironvale", ironvale.CityId);
        Assert.Equal(300, ironvale.SpareSupply);
        Assert.Equal(500, a.Cities["carford"]["Steel"].Demand);
        // Serializable with web defaults (an infinite switch price would throw).
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        Assert.Contains("\"markets\"", JsonSerializer.Serialize(a, options));

        model.Settings.Scarcity = null;
        Assert.Empty(Playground.Playground.Analyze(model).Markets["Steel"]);
    }

    [Fact]
    public void Empty_map_is_valid()
    {
        var a = Playground.Playground.Analyze(Playground.Playground.Empty());
        Assert.Empty(a.Errors);
        Assert.Empty(a.Cities);
    }

    [Fact]
    public void Invalid_input_is_reported_not_thrown()
    {
        var model = Playground.Playground.Empty();
        model.Cities.Add(new PlaygroundCity { Id = "city-1", Name = "One" });
        model.Links.Add(new PlaygroundLink { Id = "link-1", A = "city-1", B = "city-9", Mode = TransportMode.Road, DistanceKm = -5 });
        var a = Playground.Playground.Analyze(model);
        Assert.Contains(a.Errors, e => e.Contains("unknown city city-9"));
        Assert.Contains(a.Errors, e => e.Contains("distanceKm"));
        Assert.Empty(a.Cities);
    }

    [Fact]
    public void Drawn_region_prices_follow_the_map()
    {
        // A small region drawn from scratch, like a player would: a producer, a consumer, a road between them.
        var model = Playground.Playground.Empty();
        model.Settings.Congestion = null; // exact freight
        model.Cities.Add(new PlaygroundCity { Id = "city-1", Name = "Mill", X = 100, Y = 100, Goods = { ["Steel"] = new PlaygroundGood { Output = 1000, InputUse = 200, Capacity = 900 } } });
        model.Cities.Add(new PlaygroundCity { Id = "city-2", Name = "Town", X = 400, Y = 100, WorldGatewayKm = 50, Goods = { ["Steel"] = new PlaygroundGood { Output = 0, InputUse = 300, Capacity = 0 } } });
        model.Links.Add(new PlaygroundLink { Id = "link-1", A = "city-1", B = "city-2", Mode = TransportMode.Road, DistanceKm = 300, AutoDistance = true });

        var town = Playground.Playground.Analyze(model).Cities["city-2"]["Steel"].Quote!;
        var best = town.Offers[town.SelectedOfferIndex!.Value];
        Assert.Equal("city-1", best.OriginCityId);
        Assert.Equal(132, best.LandedPrice!.Value, 9); // 100 + 2 + 0.1 x 300; world is 128 + 7 = 135

        model.Settings.ImportTariffs.Clear();
        model.Links[0].DistanceKm = 400; // 142 > world 135
        town = Playground.Playground.Analyze(model).Cities["city-2"]["Steel"].Quote!;
        Assert.Equal(OriginKind.World, town.Offers[town.SelectedOfferIndex!.Value].OriginKind);

        model.Settings.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 10 }); // world 147.8 > 142
        town = Playground.Playground.Analyze(model).Cities["city-2"]["Steel"].Quote!;
        Assert.Equal("city-1", town.Offers[town.SelectedOfferIndex!.Value].OriginCityId);
    }

    [Fact]
    public void Model_round_trips_through_the_web_json_shape()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var model = Playground.Playground.FromScenario(Simulator.Scenarios.Build("G04"));
        var json = JsonSerializer.Serialize(model, options);
        Assert.Contains("\"mode\":\"Rail\"", json);
        var back = JsonSerializer.Deserialize<PlaygroundModel>(json, options)!;
        Assert.Equal(JsonSerializer.Serialize(back, options), json);
    }

    private static PlayResponse Act(PlayResponse previous, string action, string? city = null, int days = 0, RegionChange? change = null)
    {
        var r = Playground.Playground.Play(new PlayRequest { Action = action, World = previous.World, City = city, Days = days, Change = change });
        Assert.True(r.Errors.Count == 0, string.Join(" | ", r.Errors));
        return r;
    }

    private static PlayResponse Begin(string scenario) =>
        Playground.Playground.Play(new PlayRequest { Action = "start", Model = Playground.Playground.FromScenario(Simulator.Scenarios.Build(scenario)) });

    [Fact]
    public void Play_actions_run_a_session_on_a_world_the_browser_holds()
    {
        var r = Begin("corridor");
        Assert.Empty(r.Errors);
        Assert.Equal(0, r.Clock!.Day);
        r = Act(r, "load", "ironvale");
        r = Act(r, "play", days: 12);
        Assert.Equal(12, r.Days.Count);
        Assert.Equal(("ironvale", 12), (r.Clock!.Loaded, r.Clock.Day));
        r = Act(r, "switch", "carford");
        Assert.Equal(12, r.World!.Game.Saves["ironvale"].Day);
        r = Act(r, "change", change: new RegionChange { Good = "Steel", WorldPricePercent = 50 });
        r = Act(r, "play", days: 5);
        Assert.Equal(Enumerable.Range(13, 5), r.Days.Select(d => d.Day));
        Assert.True(r.Days[^1].Of("carford").Loaded);
    }

    [Fact]
    public void The_world_survives_the_trip_through_the_browser()
    {
        // The browser sends the world back as JSON; playing on from it must equal playing on in memory.
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
        var r = Act(Act(Begin("corridor"), "load", "midway"), "play", days: 10);
        var copy = new PlayResponse { World = JsonSerializer.Deserialize<PlayWorld>(JsonSerializer.Serialize(r.World, web), web) };
        var direct = Act(r, "play", days: 10).Days;
        var viaJson = Act(copy, "play", days: 10).Days;
        Assert.Equal(JsonSerializer.Serialize(direct, web), JsonSerializer.Serialize(viaJson, web));
    }

    [Theory]
    [InlineData("play", null, 5, "load a city first")]
    [InlineData("play", null, 0, "days must be 1 to 500")]
    [InlineData("load", "nowhere", 0, "no save for city 'nowhere'")]
    [InlineData("dance", null, 0, "unknown action 'dance'")]
    public void Bad_play_actions_are_reported(string action, string? city, int days, string message)
    {
        var r = Playground.Playground.Play(new PlayRequest { Action = action, World = Begin("G03").World, City = city, Days = days });
        Assert.Contains(r.Errors, e => e.Contains(message));
    }

    [Fact]
    public void An_invalid_map_cannot_start()
    {
        var model = Playground.Playground.Empty();
        model.Links.Add(new PlaygroundLink { Id = "link-1", A = "city-1", B = "city-9", Mode = TransportMode.Road, DistanceKm = 5 });
        Assert.NotEmpty(Playground.Playground.Play(new PlayRequest { Action = "start", Model = model }).Errors);
    }
}
