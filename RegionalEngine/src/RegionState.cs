using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>A good the engine knows, and the modes it can travel by.</summary>
    public sealed class ResourceDefinition
    {
        public ResourceDefinition(string resourceId, IEnumerable<TransportMode> allowedFreightModes)
        {
            ResourceId = resourceId ?? throw new ArgumentNullException(nameof(resourceId));
            AllowedFreightModes = (allowedFreightModes ?? throw new ArgumentNullException(nameof(allowedFreightModes)))
                .Distinct().OrderBy(m => m).ToList();
        }

        public string ResourceId { get; }
        /// <summary>Distinct, in enum order.</summary>
        public IReadOnlyList<TransportMode> AllowedFreightModes { get; }
    }

    /// <summary>The goods the model knows. Game names are unverified (V-10).</summary>
    public static class ResourceTable
    {
        public static List<ResourceDefinition> Default() => new List<ResourceDefinition>
        {
            // Air is left out for bulk goods: a model choice, not a game rule.
            new ResourceDefinition("Steel", new[] { TransportMode.Road, TransportMode.Rail, TransportMode.Ship }),
        };
    }

    /// <summary>
    /// Everything a quote depends on: the region file, each city's latest snapshot and the goods table. The engine
    /// reads nothing else (no clock, no files). Input order does not matter: the engine sorts everything itself.
    /// </summary>
    public sealed class RegionState
    {
        public RegionState(RegionManifest manifest, IEnumerable<CitySnapshot> snapshots, IEnumerable<ResourceDefinition> resources)
        {
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            Snapshots = (snapshots ?? throw new ArgumentNullException(nameof(snapshots))).ToList();
            Resources = (resources ?? throw new ArgumentNullException(nameof(resources))).ToList();
        }

        public RegionManifest Manifest { get; }
        /// <summary>At most one (the latest) snapshot per city.</summary>
        public IReadOnlyList<CitySnapshot> Snapshots { get; }
        public IReadOnlyList<ResourceDefinition> Resources { get; }
    }

    /// <summary>Thrown when inputs are invalid. The engine fails loudly instead of clamping.</summary>
    public sealed class RegionStateException : Exception
    {
        public RegionStateException(IReadOnlyList<string> problems)
            : base("Invalid region state:\n" + string.Join("\n", problems))
        {
            Problems = problems;
        }

        public IReadOnlyList<string> Problems { get; }
    }
}
