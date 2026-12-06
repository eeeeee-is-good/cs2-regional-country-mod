using System.Collections.Generic;

namespace Regions.Contracts
{
    /// <summary>Version number written in every data file. Bump it when an old file can no longer be read as-is.</summary>
    public static class DataVersion
    {
        public const int Current = 2;
    }

    /// <summary>
    /// What one city last reported: one file per city in the region folder, replaced each time the city publishes.
    /// Written by the mod when a city is saved, or by the simulator. A null number means unknown, never zero.
    /// </summary>
    public sealed class CitySnapshot
    {
        public int Version { get; set; } = DataVersion.Current;

        /// <summary>The city's id in the region file.</summary>
        public string CityId { get; set; } = "";

        /// <summary>How many times this city has published, starting at 1.</summary>
        public int Seq { get; set; }

        /// <summary>In-game days since the city started; null if not known.</summary>
        public double? GameDays { get; set; }

        /// <summary>Sorted by ResourceId.</summary>
        public List<ResourceObservation> Resources { get; set; } = new List<ResourceObservation>();

        /// <summary>Sorted by EndpointKey.</summary>
        public List<OutsideConnectionInfo> OutsideConnections { get; set; } = new List<OutsideConnectionInfo>();

        /// <summary>People by group (settings: PeopleGroups), sorted by GroupId. Empty = not reported (V-23).</summary>
        public List<GroupObservation> People { get; set; } = new List<GroupObservation>();

        /// <summary>Homes, counted in people. null = not reported.</summary>
        public double? Housing { get; set; }

        /// <summary>Homes the player has zoned for, built or not, counted in people. Homes are only built up to this.
        /// null = not reported (then Housing x PeopleRule.ZonedHousingRatio).</summary>
        public double? ZonedHomes { get; set; }
    }

    /// <summary>One people group in one city. null = not reported.</summary>
    public sealed class GroupObservation
    {
        public string GroupId { get; set; } = "";
        public double? Population { get; set; }
        public double? Employed { get; set; }
        public double? Jobs { get; set; }
    }

    /// <summary>One good in one city, per in-game day. A figure is either known and used, or null and ignored.</summary>
    public sealed class ResourceObservation
    {
        public string ResourceId { get; set; } = "";
        public double? RealizedOutputPerGameDay { get; set; }
        public double? InputUsePerGameDay { get; set; }
        /// <summary>How much the city could make. null = unknown, so the offer is not capped.</summary>
        public double? CapacityEstimatePerGameDay { get; set; }
        public int? ProducerCompanyCount { get; set; }
    }

    public sealed class OutsideConnectionInfo
    {
        /// <summary>Stable key for this connection within its city. Never an ECS entity index (V-08).</summary>
        public string EndpointKey { get; set; } = "";
        public ConnectionKind Kind { get; set; }
        /// <summary>Modes for Kind=Transport; empty for utilities.</summary>
        public List<TransportMode> TransportModes { get; set; } = new List<TransportMode>();
    }
}
