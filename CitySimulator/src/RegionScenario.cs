using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;

namespace Regions.Simulator
{
    /// <summary>
    /// A synthetic region: the region file plus each city's latest snapshot, as a region folder would hold them.
    /// </summary>
    public sealed class RegionScenario
    {
        public RegionScenario(string name, string description)
        {
            Name = name;
            Description = description;
            Manifest = new RegionManifest
            {
                RegionId = "region-" + name.ToLowerInvariant(),
                Parameters = new ModelParameters
                {
                    // Test values. Arbitrary model inputs, not game constants.
                    ModeCosts =
                    {
                        new ModeCost { Mode = TransportMode.Road, FixedCost = 2, CostPerKm = 0.1 },
                        new ModeCost { Mode = TransportMode.Rail, FixedCost = 18, CostPerKm = 0.04 },
                        new ModeCost { Mode = TransportMode.Ship, FixedCost = 30, CostPerKm = 0.01 },
                    },
                    ResourcePrices = { new ResourcePrice { ResourceId = "Steel", RegionalProducerPriceIndex = 100, WorldProducerPriceIndex = 128 } },
                },
            };
        }

        public string Name { get; }
        public string Description { get; }
        public RegionManifest Manifest { get; }
        public List<ResourceDefinition> Resources { get; } = ResourceTable.Default();

        private readonly SortedDictionary<string, CitySnapshot> _latest = new SortedDictionary<string, CitySnapshot>(StringComparer.Ordinal);
        /// <summary>Each city's latest snapshot, in city id order.</summary>
        public IReadOnlyList<CitySnapshot> LatestSnapshots => _latest.Values.ToList();

        public RegionScenario City(string cityId, string displayName)
        {
            Manifest.Cities.Add(new CityEntry { CityId = cityId, DisplayName = displayName, SaveRef = "synthetic-" + cityId });
            return this;
        }

        public RegionScenario Link(string linkId, string cityA, string endpointA, string cityB, string endpointB,
                                   TransportMode mode, double distanceKm, bool bidirectional = true, bool broken = false)
        {
            Manifest.Links.Add(new LinkEntry
            {
                LinkId = linkId,
                A = new EndpointRef { CityId = cityA, EndpointKey = endpointA },
                B = new EndpointRef { CityId = cityB, EndpointKey = endpointB },
                Mode = mode,
                DistanceKm = distanceKm,
                Bidirectional = bidirectional,
                Broken = broken,
            });
            return this;
        }

        public RegionScenario WorldGateway(string cityId, string endpointKey, TransportMode mode, double distanceKm)
        {
            Manifest.WorldGateways.Add(new WorldGateway { CityId = cityId, EndpointKey = endpointKey, Mode = mode, DistanceKm = distanceKm });
            return this;
        }

        public RegionScenario ImportTariff(string resourceId, double adValoremPercent, double specificPerUnit = 0)
        {
            Manifest.Parameters.ImportTariffs.Add(new ImportTariff
            {
                ResourceId = resourceId, AdValoremPercent = adValoremPercent, SpecificPerUnit = specificPerUnit,
            });
            return this;
        }

        /// <summary>Makes the snapshot its city's latest.</summary>
        public void Publish(CitySnapshot snapshot) => _latest[snapshot.CityId] = snapshot;

        public RegionScenario Publish(params SyntheticCity[] cities)
        {
            foreach (var c in cities) Publish(c.Capture());
            return this;
        }

        public RegionState ToState() => new RegionState(Manifest, _latest.Values, Resources);

        /// <summary>Sorts every list in the region file, so identical regions are saved as identical bytes.</summary>
        public RegionScenario SortManifest()
        {
            Sort(Manifest.Cities, (x, y) => string.CompareOrdinal(x.CityId, y.CityId));
            Sort(Manifest.Links, (x, y) => string.CompareOrdinal(x.LinkId, y.LinkId));
            Sort(Manifest.WorldGateways, (x, y) =>
            {
                var c = string.CompareOrdinal(x.CityId, y.CityId);
                return c != 0 ? c : string.CompareOrdinal(x.EndpointKey, y.EndpointKey);
            });
            Sort(Manifest.Parameters.ModeCosts, (x, y) => x.Mode.CompareTo(y.Mode));
            Sort(Manifest.Parameters.ResourcePrices, (x, y) => string.CompareOrdinal(x.ResourceId, y.ResourceId));
            Sort(Manifest.Parameters.ImportTariffs, (x, y) => string.CompareOrdinal(x.ResourceId, y.ResourceId));
            return this;
        }

        // Stable sort (List.Sort is not stable).
        private static void Sort<T>(List<T> list, Comparison<T> cmp)
        {
            var sorted = list.Select((item, i) => (item, i)).OrderBy(x => x.item, Comparer<T>.Create(cmp)).ThenBy(x => x.i).Select(x => x.item).ToList();
            list.Clear();
            list.AddRange(sorted);
        }
    }
}
