using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>
    /// Everything a quote depends on: the region file (with its goods and settings) and each city's latest snapshot.
    /// The engine reads nothing else (no clock, no files). Input order does not matter: the engine sorts everything.
    /// </summary>
    public sealed class RegionState
    {
        /// <param name="extraLinkLoad">Traffic on links that is not goods, such as commuters, in goods per day by link id.</param>
        public RegionState(RegionManifest manifest, IEnumerable<CitySnapshot> snapshots, IReadOnlyDictionary<string, double>? extraLinkLoad = null)
        {
            Manifest = manifest ?? throw new ArgumentNullException(nameof(manifest));
            Snapshots = (snapshots ?? throw new ArgumentNullException(nameof(snapshots))).ToList();
            ExtraLinkLoad = extraLinkLoad ?? new Dictionary<string, double>();
        }

        public RegionManifest Manifest { get; }
        /// <summary>At most one (the latest) snapshot per city.</summary>
        public IReadOnlyList<CitySnapshot> Snapshots { get; }
        /// <summary>Traffic on links besides goods (commuters), by link id. It takes room, so it adds to congestion.</summary>
        public IReadOnlyDictionary<string, double> ExtraLinkLoad { get; }

        /// <summary>The good with this id, or null.</summary>
        public GoodDefinition? Good(string id) =>
            Manifest.Parameters.Goods.FirstOrDefault(g => string.Equals(g.Id, id, StringComparison.Ordinal));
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
