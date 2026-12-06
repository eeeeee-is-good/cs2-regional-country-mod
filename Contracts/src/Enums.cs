// Project-owned enums, not game enums. They are saved as their names, never as numbers.

namespace Regions.Contracts
{
    /// <summary>Transport mode of a link or outside connection. The mapping from the game's outside connection flags is
    /// unverified (V-06).</summary>
    public enum TransportMode { Road, Rail, Ship, Air }

    /// <summary>Outside connection kind. Utility connections never carry goods.</summary>
    public enum ConnectionKind { Transport, Electricity, Water, Sewage }

    public enum OriginKind { City, World }

    /// <summary>Where a good sits in a supply chain (plan step 9c). People buy finished goods and services only; raw goods
    /// and parts are used by factories (and other businesses, for example construction). Services (step 9d) are sold by
    /// shops (meals, lodging, entertainment: a local good) or offices (office services: weightless, traded); households
    /// use them per person and businesses as inputs.</summary>
    public enum GoodStage { Raw, Part, Finished, Service }

    /// <summary>The kind of zoned land an industry's companies need (plan step 9d), as CS2's zones: extractors (farms,
    /// mines, oil wells: specialised industry lots), industrial, commercial (shops) and office. Homes are zoned
    /// separately (ZonedHomes).</summary>
    public enum ZoneType { Extraction, Industrial, Commercial, Office }

    /// <summary>Why an offer cannot be used.</summary>
    public enum ExcludedReason
    {
        /// <summary>No usable route from the supplier to the destination.</summary>
        NoPath,
        /// <summary>A route exists, but not in a mode this good can travel by.</summary>
        ModeIncompatible,
        /// <summary>The supplier has no spare to sell.</summary>
        NoSupply,
        /// <summary>The supplier's figures are not known. Unknown is never treated as zero.</summary>
        UnknownSupply,
        /// <summary>The destination has no usable world connection.</summary>
        NoWorldGateway,
        /// <summary>The good has no price or definition.</summary>
        UnknownResource,
    }
}
