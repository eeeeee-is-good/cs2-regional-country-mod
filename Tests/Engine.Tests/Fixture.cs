using System.Text.Json;
using Regions.Contracts;
using Regions.Contracts.Tests;
using Xunit;

namespace Regions.Engine.Tests;

/// <summary>
/// A mutable two-producer, one-consumer region. Tests change it, then quote.
///   city-a Ironvale: makes 1000, uses 700, capacity 1200 (spare 300); road and rail gates east, a power line.
///   city-b Carford: uses 500, makes none; road and rail gates west, road to the world (100 km), a water main.
///   city-c Lonepeak: makes 5000, uses 100; one road gate, no links (it must never influence city-b).
///   Links a-b: rail 400 km and road 400 km. Costs: road 2 + 0.1/km, rail 18 + 0.04/km, ship 30 + 0.01/km.
///   Steel: regional producer price 100, world 128. Carford pays 134 by rail; road is 142, the world 140.
/// </summary>
public sealed class Fixture
{
    public RegionManifest Manifest { get; set; } = new();
    public List<CitySnapshot> Snapshots { get; set; } = new();
    public List<ResourceDefinition> Resources { get; set; } = ResourceTable.Default();

    public static Fixture GoldenBasic()
    {
        static OutsideConnectionInfo Gate(string key, TransportMode mode) =>
            new() { EndpointKey = key, Kind = ConnectionKind.Transport, TransportModes = { mode } };
        static ResourceObservation Steel(double? output, double? use, double? capacity, int companies) =>
            new() { ResourceId = "Steel", RealizedOutputPerGameDay = output, InputUsePerGameDay = use, CapacityEstimatePerGameDay = capacity, ProducerCompanyCount = companies };
        static LinkEntry Link(string id, TransportMode mode, string gateA, string gateB) => new()
        {
            LinkId = id, Mode = mode, DistanceKm = 400,
            A = new EndpointRef { CityId = "city-a", EndpointKey = gateA },
            B = new EndpointRef { CityId = "city-b", EndpointKey = gateB },
        };

        return new Fixture
        {
            Manifest = new RegionManifest
            {
                RegionId = "region-basic",
                Cities =
                {
                    new CityEntry { CityId = "city-a", DisplayName = "Ironvale (producer)" },
                    new CityEntry { CityId = "city-b", DisplayName = "Carford (consumer)" },
                    new CityEntry { CityId = "city-c", DisplayName = "Lonepeak (isolated)" },
                },
                Links =
                {
                    Link("ab-rail-01", TransportMode.Rail, "oc-rail-east-01", "oc-rail-west-01"),
                    Link("ab-road-01", TransportMode.Road, "oc-road-east-01", "oc-road-west-01"),
                },
                WorldGateways = { new WorldGateway { CityId = "city-b", EndpointKey = "oc-road-south-01", Mode = TransportMode.Road, DistanceKm = 100 } },
                Parameters = new ModelParameters
                {
                    ModeCosts =
                    {
                        new ModeCost { Mode = TransportMode.Road, FixedCost = 2, CostPerKm = 0.1 },
                        new ModeCost { Mode = TransportMode.Rail, FixedCost = 18, CostPerKm = 0.04 },
                        new ModeCost { Mode = TransportMode.Ship, FixedCost = 30, CostPerKm = 0.01 },
                    },
                    ResourcePrices = { new ResourcePrice { ResourceId = "Steel", RegionalProducerPriceIndex = 100, WorldProducerPriceIndex = 128 } },
                },
            },
            Snapshots =
            {
                new CitySnapshot
                {
                    CityId = "city-a", Seq = 1, GameDays = 120,
                    Resources = { Steel(1000, 700, 1200, 4) },
                    OutsideConnections =
                    {
                        new OutsideConnectionInfo { EndpointKey = "oc-power-north-01", Kind = ConnectionKind.Electricity },
                        Gate("oc-rail-east-01", TransportMode.Rail),
                        Gate("oc-road-east-01", TransportMode.Road),
                    },
                },
                new CitySnapshot
                {
                    CityId = "city-b", Seq = 1,
                    Resources = { Steel(0, 500, null, 0) },
                    OutsideConnections =
                    {
                        Gate("oc-rail-west-01", TransportMode.Rail),
                        Gate("oc-road-south-01", TransportMode.Road),
                        Gate("oc-road-west-01", TransportMode.Road),
                        new OutsideConnectionInfo { EndpointKey = "oc-water-west-01", Kind = ConnectionKind.Water },
                    },
                },
                new CitySnapshot
                {
                    CityId = "city-c", Seq = 1, GameDays = 30,
                    Resources = { Steel(5000, 100, 6000, 12) },
                    OutsideConnections = { Gate("oc-road-north-01", TransportMode.Road) },
                },
            },
        };
    }

    public RegionState State() => new(Manifest, Snapshots, Resources);

    public QuoteResult Quote(string dest = "city-b", string resource = "Steel") =>
        new LandedCostEngine().Quote(State(), new QuoteRequest { DestCityId = dest, ResourceId = resource });

    public CitySnapshot City(string cityId) => Snapshots.Single(s => s.CityId == cityId);
    public ResourceObservation Steel(string cityId) => City(cityId).Resources.Single(r => r.ResourceId == "Steel");
    public LinkEntry Link(string linkId) => Manifest.Links.Single(l => l.LinkId == linkId);
    public ModeCost Cost(TransportMode mode) => Manifest.Parameters.ModeCosts.Single(c => c.Mode == mode);
    public void RemoveLink(string linkId) => Manifest.Links.RemoveAll(l => l.LinkId == linkId);
    public void SetSteelModes(params TransportMode[] modes) =>
        Resources = Resources.Select(r => r.ResourceId == "Steel" ? new ResourceDefinition("Steel", modes) : r).ToList();
}

public static class Q
{
    public static Offer From(this QuoteResult q, string cityId) => q.Offers.Single(o => o.OriginCityId == cityId);
    public static Offer World(this QuoteResult q) => q.Offers.Single(o => o.OriginKind == OriginKind.World);
    public static Offer? Selected(this QuoteResult q) => q.SelectedOfferIndex is int i ? q.Offers[i] : null;

    public static byte[] Bytes(QuoteResult q) => JsonSerializer.SerializeToUtf8Bytes(q, ContractJson.Options);

    /// <summary>Offers and selection only, for comparing quotes whose inputs legitimately differ.</summary>
    public static string Decision(QuoteResult q) =>
        JsonSerializer.Serialize(new { q.Offers, q.SelectedOfferIndex }, ContractJson.Options);

    public static void AssertExcluded(Offer o, ExcludedReason reason)
    {
        Assert.False(o.Eligible);
        Assert.Equal(reason, o.ExcludedReason);
        Assert.Empty(o.Path);
        Assert.Null(o.ProducerPrice);
        Assert.Null(o.Freight);
        Assert.Null(o.LandedPrice);
    }

    public static void AssertEligible(Offer o, double landed, params string[] path)
    {
        Assert.True(o.Eligible, $"expected eligible, got {o.ExcludedReason}");
        Assert.Null(o.ExcludedReason);
        Assert.Equal(landed, o.LandedPrice!.Value, 9);
        if (o.OriginKind == OriginKind.City) Assert.Equal(path, o.Path);
    }
}
