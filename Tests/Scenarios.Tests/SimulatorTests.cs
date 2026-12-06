using System.Text.Json;
using Regions.Contracts;
using Regions.Contracts.Tests;
using Regions.Engine;
using Regions.Simulator;
using Xunit;

namespace Regions.ScenarioTests;

public class SimulatorTests
{
    [Fact]
    public void Capture_publishes_increasing_seq()
    {
        var city = Scenarios.Ironvale();
        Assert.Equal(new[] { 1, 2, 3 }, new[] { city.Capture().Seq, city.Capture().Seq, city.Capture().Seq });
        Assert.Equal(3, city.LastSeq);
    }

    [Fact]
    public void Lists_are_sorted_whatever_the_declaration_order()
    {
        var s = new SyntheticCity("x")
            .Gate("oc-z", TransportMode.Road).Gate("oc-a", TransportMode.Rail).Utility("oc-m", ConnectionKind.Water)
            .Resource("Wood", 1, 1, 1).Resource("Steel", 1, 1, 1)
            .Capture();
        Assert.Equal(new[] { "oc-a", "oc-m", "oc-z" }, s.OutsideConnections.Select(o => o.EndpointKey));
        Assert.Equal(new[] { "Steel", "Wood" }, s.Resources.Select(r => r.ResourceId));
    }

    [Fact]
    public void A_capture_is_not_changed_by_later_edits_to_the_city()
    {
        var city = Scenarios.Ironvale();
        var s1 = city.Capture();
        var before = JsonSerializer.Serialize(s1, ContractJson.Options);
        city.Resource("Steel", 1, 1, 1).Gate("oc-new", TransportMode.Ship).Advance(30);
        Assert.Equal(before, JsonSerializer.Serialize(s1, ContractJson.Options));
    }

    [Fact]
    public void Null_means_unknown_and_survives_capture()
    {
        var s = Scenarios.Carford().Capture();
        var steel = Assert.Single(s.Resources);
        Assert.Null(steel.CapacityEstimatePerGameDay);
        Assert.Equal(0d, steel.RealizedOutputPerGameDay); // measured zero, not unknown
        Assert.Contains("\"capacityEstimatePerGameDay\": null", JsonSerializer.Serialize(s, ContractJson.Options));
    }

    [Fact]
    public void Clock_only_moves_forward_and_nothing_accumulates()
    {
        var city = Scenarios.Ironvale();
        var s1 = city.Capture();
        city.Advance(30);
        var s2 = city.Capture();
        Assert.Equal(30, s2.GameDays);
        // Nothing is produced between captures.
        Assert.Equal(s1.Resources[0].RealizedOutputPerGameDay, s2.Resources[0].RealizedOutputPerGameDay);
        Assert.Throws<ArgumentOutOfRangeException>(() => { city.Advance(-1); });

        var unknownClock = new SyntheticCity("u") { GameDays = null };
        unknownClock.Advance(5);
        Assert.Null(unknownClock.Capture().GameDays);
    }

    [Fact]
    public void Identical_cities_produce_identical_bytes()
    {
        Assert.Equal(JsonSerializer.Serialize(Scenarios.Ironvale().Capture(), ContractJson.Options),
                     JsonSerializer.Serialize(Scenarios.Ironvale().Capture(), ContractJson.Options));
    }

    [Fact]
    public void Publish_keeps_the_latest_snapshot_per_city()
    {
        var region = new RegionScenario("t", "t").City("ironvale", "I").City("carford", "C");
        var ironvale = Scenarios.Ironvale();
        region.Publish(ironvale.Capture());
        region.Publish(Scenarios.Carford().Capture());
        region.Publish(ironvale.Capture());
        Assert.Equal(new[] { "carford", "ironvale" }, region.LatestSnapshots.Select(s => s.CityId));
        Assert.Equal(2, region.LatestSnapshots.Single(s => s.CityId == "ironvale").Seq);
    }
}
