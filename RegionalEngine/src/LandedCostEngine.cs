using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>
    /// What one good costs delivered to one city. Each supplier city offers its spare at the producer price plus any
    /// scarcity premium plus freight along the cheapest usable route; each world connection of the destination offers
    /// world goods plus freight plus the import tariff. The cheapest eligible offer wins.
    /// Pure and deterministic: no files, no clock, no randomness, ordinal sorting everywhere. A modeled price, never a
    /// shipment. The result is its own explanation: every offer considered, with its reason or price parts.
    /// </summary>
    public sealed class LandedCostEngine
    {
        /// <summary>0.6.0: simplified model (docs/PLAN.md): no data ageing, subsidies or replay hashes.</summary>
        public const string EngineVersion = "0.6.0";

        private static readonly TransportMode[] AllModes =
            (TransportMode[])System.Enum.GetValues(typeof(TransportMode));

        /// <summary>
        /// The supply and demand behind scarcity pricing for one good: per supplier, its spare, the cities leaning on it
        /// and the cleared price. Empty when the region has no scarcity rule. See ScarcityEvaluator.
        /// </summary>
        public IReadOnlyList<SupplierMarket> Markets(RegionState state, string resourceId)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            var problems = RegionStateValidator.Validate(state);
            if (problems.Count > 0) throw new RegionStateException(problems);
            return QuoteContext.Create(state, resourceId).Markets;
        }

        public QuoteResult Quote(RegionState state, QuoteRequest request)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (request == null) throw new ArgumentNullException(nameof(request));

            var problems = RegionStateValidator.Validate(state);
            var m = state.Manifest;
            if (string.IsNullOrEmpty(request.ResourceId)) problems.Add("request: empty resourceId");
            if (m.Cities != null && !m.Cities.Any(c => string.Equals(c.CityId, request.DestCityId, StringComparison.Ordinal)))
                problems.Add($"request: destination city {request.DestCityId} is not in the region");
            if (problems.Count > 0) throw new RegionStateException(problems);

            var ctx = QuoteContext.Create(state, request.ResourceId);
            var dest = request.DestCityId;
            var offers = new List<Offer>();

            // One offer per supplier city whose latest snapshot reports this good, ordered by city id.
            foreach (var city in m.Cities.OrderBy(c => c.CityId, StringComparer.Ordinal))
            {
                if (string.Equals(city.CityId, dest, StringComparison.Ordinal)) continue;
                if (!ctx.Latest.TryGetValue(city.CityId, out var snapshot)) continue;
                var obs = ctx.Observation(snapshot);
                if (obs == null) continue;
                offers.Add(CityOffer(ctx, dest, snapshot.CityId, obs));
            }

            // One offer per world connection of the destination, ordered by endpoint key.
            foreach (var gw in ctx.GatewaysOf(dest))
                offers.Add(WorldOffer(ctx, gw));

            int? selected = null;
            for (var i = 0; i < offers.Count; i++)
            {
                if (!offers[i].Eligible) continue;
                if (selected == null || offers[i].LandedPrice!.Value < offers[selected.Value].LandedPrice!.Value) selected = i;
            }

            return new QuoteResult
            {
                DestCityId = dest,
                ResourceId = request.ResourceId,
                EngineVersion = EngineVersion,
                Offers = offers,
                SelectedOfferIndex = selected,
            };
        }

        // Exclusion order: UnknownResource, then NoPath or ModeIncompatible, then UnknownSupply, then NoSupply.
        internal static Offer CityOffer(QuoteContext ctx, string dest, string origin, ResourceObservation obs)
        {
            var offer = new Offer { OriginKind = OriginKind.City, OriginCityId = origin };

            if (!ctx.Known) return Exclude(offer, ExcludedReason.UnknownResource);

            var route = ctx.RouteBetween(origin, dest);
            if (route == null)
            {
                var anyMode = ctx.Graph.Cheapest(origin, dest, AllModes);
                return Exclude(offer, anyMode == null ? ExcludedReason.NoPath : ExcludedReason.ModeIncompatible);
            }

            var supply = SupplyRule.Evaluate(obs);
            offer.EffectiveRegionalOfferPerGameDay = supply.EffectiveOfferPerGameDay;
            if (supply.ExcludedReason != null) return Exclude(offer, supply.ExcludedReason.Value);

            offer.Path = route.LinkIds.ToList();
            // Trade between the region's cities pays no customs. Scarcity raises the supplier's price.
            return Price(offer, ctx.Price!.RegionalProducerPriceIndex, ctx.PremiumOf(origin), route.Cost, tariff: 0);
        }

        // World offers: UnknownResource, then NoWorldGateway (connection or mode cost missing), then ModeIncompatible.
        internal static Offer WorldOffer(QuoteContext ctx, WorldGateway gw)
        {
            var offer = new Offer { OriginKind = OriginKind.World, WorldGatewayEndpointKey = gw.EndpointKey };

            if (!ctx.Known) return Exclude(offer, ExcludedReason.UnknownResource);
            if (!ctx.Costs.TryGetValue(gw.Mode, out var cost) || !RouteGraph.EndpointCarries(ctx.Latest, gw.CityId, gw.EndpointKey, gw.Mode))
                return Exclude(offer, ExcludedReason.NoWorldGateway);
            if (!ctx.Resource!.AllowedFreightModes.Contains(gw.Mode)) return Exclude(offer, ExcludedReason.ModeIncompatible);

            var freight = cost.FixedCost + cost.CostPerKm * gw.DistanceKm;
            if (!Num.IsFinite(freight))
                throw new RegionStateException(new[] { $"worldGateways[{gw.CityId}/{gw.EndpointKey}]: freight cost overflows" });
            var world = ctx.Price!.WorldProducerPriceIndex;
            // World goods pay customs; regional scarcity never applies to them.
            return Price(offer, world, scarcity: 0, freight, tariff: ctx.TariffFor(world));
        }

        private static Offer Price(Offer offer, double producerPrice, double scarcity, double freight, double tariff)
        {
            var landed = producerPrice + scarcity + freight + tariff;
            if (!Num.IsFiniteNonNegative(tariff) || !Num.IsFiniteNonNegative(scarcity))
                throw new RegionStateException(new[] { $"price parts out of range (scarcity {scarcity}, tariff {tariff})" });
            if (!Num.IsFiniteNonNegative(landed))
                throw new RegionStateException(new[] { $"landed price is not finite and non-negative ({landed})" });

            offer.Eligible = true;
            offer.ExcludedReason = null;
            offer.ProducerPrice = producerPrice;
            offer.ScarcityPremium = scarcity;
            offer.Freight = freight;
            offer.Tariff = tariff;
            offer.LandedPrice = landed;
            return offer;
        }

        private static Offer Exclude(Offer offer, ExcludedReason reason)
        {
            offer.Eligible = false;
            offer.ExcludedReason = reason;
            offer.Path = new List<string>();
            offer.ProducerPrice = offer.ScarcityPremium = offer.Freight = offer.Tariff = offer.LandedPrice = null;
            return offer;
        }
    }

    /// <summary>Everything a quote needs for one good, worked out once: routes, the tariff and scarcity premiums.</summary>
    internal sealed class QuoteContext
    {
        private readonly Dictionary<string, Route?> _routes = new Dictionary<string, Route?>(StringComparer.Ordinal);
        private Dictionary<string, double> _premiums = new Dictionary<string, double>(StringComparer.Ordinal);

        private QuoteContext(RegionState state, string resourceId)
        {
            State = state;
            Manifest = state.Manifest;
            ResourceId = resourceId;
            Latest = state.Snapshots.ToDictionary(s => s.CityId, StringComparer.Ordinal);
            Graph = new RouteGraph(Manifest, Latest);
            Costs = Manifest.Parameters.ModeCosts.ToDictionary(c => c.Mode);
            Resource = state.Resources.FirstOrDefault(r => string.Equals(r.ResourceId, resourceId, StringComparison.Ordinal));
            Price = Manifest.Parameters.ResourcePrices.FirstOrDefault(r => string.Equals(r.ResourceId, resourceId, StringComparison.Ordinal));
            Tariff = PolicyEvaluator.TariffFor(Manifest, resourceId);
        }

        public static QuoteContext Create(RegionState state, string resourceId)
        {
            var ctx = new QuoteContext(state, resourceId);
            // Scarcity needs routes, the tariff and world offers, so it is solved last.
            ctx.Markets = ScarcityEvaluator.Solve(ctx);
            ctx._premiums = ctx.Markets.ToDictionary(x => x.CityId, x => x.Premium, StringComparer.Ordinal);
            return ctx;
        }

        public RegionState State { get; }
        public RegionManifest Manifest { get; }
        public string ResourceId { get; }
        public Dictionary<string, CitySnapshot> Latest { get; }
        public RouteGraph Graph { get; }
        public Dictionary<TransportMode, ModeCost> Costs { get; }
        public ResourceDefinition? Resource { get; }
        public ResourcePrice? Price { get; }
        public ImportTariff? Tariff { get; }
        public IReadOnlyList<SupplierMarket> Markets { get; private set; } = Array.Empty<SupplierMarket>();

        public bool Known => Resource != null && Price != null;

        public ResourceObservation? Observation(CitySnapshot snapshot) =>
            snapshot.Resources.FirstOrDefault(r => string.Equals(r.ResourceId, ResourceId, StringComparison.Ordinal));

        /// <summary>Cheapest route in a mode the good can use (cached). null when none or the good is unknown.</summary>
        public Route? RouteBetween(string from, string to)
        {
            if (Resource == null) return null;
            var key = from + "\u0000" + to;
            if (!_routes.TryGetValue(key, out var route)) _routes[key] = route = Graph.Cheapest(from, to, Resource.AllowedFreightModes);
            return route;
        }

        public IEnumerable<WorldGateway> GatewaysOf(string cityId) =>
            Manifest.WorldGateways
                .Where(g => string.Equals(g.CityId, cityId, StringComparison.Ordinal))
                .OrderBy(g => g.EndpointKey, StringComparer.Ordinal);

        public double TariffFor(double worldPrice) => Tariff == null ? 0 : PolicyEvaluator.TariffPerUnit(Tariff, worldPrice);

        public double PremiumOf(string supplier) => _premiums.TryGetValue(supplier, out var p) ? p : 0;
    }
}
