using System.Collections.Generic;

namespace Regions.Contracts
{
    public sealed class QuoteRequest
    {
        public string DestCityId { get; set; } = "";
        public string ResourceId { get; set; } = "";
    }

    /// <summary>
    /// What one good costs delivered to one city, with every offer considered and why. A modeled price, not a
    /// shipment. For each eligible offer: ProducerPrice + ScarcityPremium + Freight + Congestion + Tariff = LandedPrice.
    /// </summary>
    public sealed class QuoteResult
    {
        public string DestCityId { get; set; } = "";
        public string ResourceId { get; set; } = "";
        public string EngineVersion { get; set; } = "";
        /// <summary>City offers by city id, then world offers: the destination's own connections by key, then other
        /// cities' connections it can reach, by city and key.</summary>
        public List<Offer> Offers { get; set; } = new List<Offer>();
        /// <summary>The cheapest eligible offer (ties go to the earlier one); null if none.</summary>
        public int? SelectedOfferIndex { get; set; }
    }

    public sealed class Offer
    {
        public OriginKind OriginKind { get; set; }
        /// <summary>The supplier city; null for world offers.</summary>
        public string? OriginCityId { get; set; }
        /// <summary>The world connection used; null for city offers.</summary>
        public string? WorldGatewayEndpointKey { get; set; }
        /// <summary>The city whose world connection is used (the destination itself, or a port it can reach); null for
        /// city offers.</summary>
        public string? WorldGatewayCityId { get; set; }
        /// <summary>Link ids in travel order (for world goods, from the port city); empty when ineligible or bought at
        /// the destination's own world connection.</summary>
        public List<string> Path { get; set; } = new List<string>();
        public bool Eligible { get; set; }
        public ExcludedReason? ExcludedReason { get; set; }
        /// <summary>Price parts; null when the offer is ineligible.</summary>
        public double? ProducerPrice { get; set; }
        public double? ScarcityPremium { get; set; }
        /// <summary>Freight at normal cost.</summary>
        public double? Freight { get; set; }
        /// <summary>The extra freight because the route is busy (0 when quiet or without congestion).</summary>
        public double? Congestion { get; set; }
        public double? Tariff { get; set; }
        public double? LandedPrice { get; set; }
        /// <summary>The supplier's spare per game day (city offers only).</summary>
        public double? EffectiveRegionalOfferPerGameDay { get; set; }
    }
}
