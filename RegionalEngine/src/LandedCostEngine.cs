using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>
    /// What one good costs delivered to one city. Each supplier city offers its spare at the producer price plus any
    /// scarcity premium plus freight (and congestion) along the cheapest usable route; each world connection of the
    /// destination offers world goods plus freight (and congestion) plus the import tariff. The cheapest eligible offer
    /// wins. Congestion depends on the flows of every good, so the region's traffic is solved once per RegionState and
    /// reused by every quote on it (a RegionState must not be changed after it has been quoted).
    /// Pure and deterministic: no files, no clock, no randomness, ordinal sorting everywhere. A modeled price, never a
    /// shipment. The result is its own explanation: every offer considered, with its reason or price parts.
    /// </summary>
    public sealed class LandedCostEngine
    {
        /// <summary>0.6.0: simplified model (docs/PLAN.md): no data ageing, subsidies or replay hashes.
        /// 0.7.0: goods from the settings; congestion and flows (plan step 5).
        /// 0.8.0: weightless goods (no freight, no congestion, any mode) and local goods (never traded): step 9d.</summary>
        public const string EngineVersion = "0.8.0";

        private sealed class Solution
        {
            public Solution(TrafficState traffic) => Traffic = traffic;
            public TrafficState Traffic { get; }
            public Dictionary<string, QuoteContext> Contexts { get; } = new Dictionary<string, QuoteContext>(StringComparer.Ordinal);
            /// <summary>The route graph at the solved traffic, shared by every good's context.</summary>
            public RouteGraph? Graph { get; set; }
        }

        private readonly ConditionalWeakTable<RegionState, Solution> _solutions = new ConditionalWeakTable<RegionState, Solution>();

        private Solution Solve(RegionState state) => _solutions.GetValue(state, s =>
        {
            var problems = RegionStateValidator.Validate(s);
            if (problems.Count > 0) throw new RegionStateException(problems);
            return new Solution(TrafficSolver.Solve(s));
        });

        private QuoteContext Context(RegionState state, string resourceId)
        {
            var solution = Solve(state);
            lock (solution.Contexts)
            {
                if (!solution.Contexts.TryGetValue(resourceId, out var ctx))
                {
                    solution.Graph ??= new RouteGraph(state.Manifest, state.Snapshots.ToDictionary(x => x.CityId, StringComparer.Ordinal), solution.Traffic.LinkMultiplier);
                    solution.Contexts[resourceId] = ctx = QuoteContext.Create(state, resourceId, solution.Traffic, solution.Graph);
                }
                return ctx;
            }
        }

        /// <summary>How busy every link and world connection is, and where each city buys each good.</summary>
        public TrafficState Traffic(RegionState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            return Solve(state).Traffic;
        }

        /// <summary>
        /// What the world pays for a city's exports of a good: the good's fixed export price (ExportPrice, or the producer
        /// price when not set), when the city can reach a world connection the good can use (its own, or another city's
        /// along a usable route). In CS2 (1.7.0f1) the world pays the good's fixed price when the goods arrive, with no
        /// freight taken off. null when no world connection can be reached: the city cannot export.
        /// </summary>
        public double? WorldExportPrice(RegionState state, string cityId, string resourceId)
        {
            var ctx = Context(state, resourceId);
            if (!ctx.Known || ctx.Good!.Local) return null;   // a local good is never exported
            foreach (var gw in ctx.Manifest.WorldGateways.OrderBy(g => g.CityId, StringComparer.Ordinal).ThenBy(g => g.EndpointKey, StringComparer.Ordinal))
            {
                if (!ctx.CarriedBy(gw.Mode) || !ctx.Costs.ContainsKey(gw.Mode)
                    || !RouteGraph.EndpointCarries(ctx.Latest, gw.CityId, gw.EndpointKey, gw.Mode)) continue;
                if (gw.CityId == cityId || ctx.RouteBetween(cityId, gw.CityId) != null) return ExportPriceOf(ctx.Good);
            }
            return null;
        }

        /// <summary>The fixed price the world pays for a good: its ExportPrice, or its producer price when not set.</summary>
        public static double ExportPriceOf(GoodDefinition good) => good.ExportPrice ?? good.ProducerPrice;

        private static readonly TransportMode[] AllModes =
            (TransportMode[])System.Enum.GetValues(typeof(TransportMode));

        /// <summary>
        /// The supply and demand behind scarcity pricing for one good: per supplier, its spare, the cities leaning on it
        /// and the cleared price. Empty when the region has no scarcity rule. See ScarcityEvaluator.
        /// </summary>
        public IReadOnlyList<SupplierMarket> Markets(RegionState state, string resourceId)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            return Context(state, resourceId).Markets;
        }

        public QuoteResult Quote(RegionState state, QuoteRequest request)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (request == null) throw new ArgumentNullException(nameof(request));

            // A state already solved was validated then (it must not change after it has been quoted): not again per quote.
            var problems = _solutions.TryGetValue(state, out _) ? new List<string>() : RegionStateValidator.Validate(state);
            var m = state.Manifest;
            if (string.IsNullOrEmpty(request.ResourceId)) problems.Add("request: empty resourceId");
            if (m.Cities != null && !m.Cities.Any(c => string.Equals(c.CityId, request.DestCityId, StringComparison.Ordinal)))
                problems.Add($"request: destination city {request.DestCityId} is not in the region");
            if (problems.Count > 0) throw new RegionStateException(problems);

            var dest = request.DestCityId;
            var (offers, selected) = BuildOffers(Context(state, request.ResourceId), dest);
            return new QuoteResult
            {
                DestCityId = dest,
                ResourceId = request.ResourceId,
                EngineVersion = EngineVersion,
                Offers = offers,
                SelectedOfferIndex = selected,
            };
        }

        /// <summary>Every offer for one destination, and the cheapest eligible one (ties go to the earlier offer).</summary>
        internal static (List<Offer> Offers, int? Selected) BuildOffers(QuoteContext ctx, string dest)
        {
            var m = ctx.Manifest;
            var offers = new List<Offer>();
            // A local good (the shops' services) is sold only where it is made: nothing is offered to another city.
            if (ctx.Good?.Local == true) return (offers, null);

            // One offer per supplier city whose latest snapshot reports this good, ordered by city id.
            foreach (var city in m.Cities.OrderBy(c => c.CityId, StringComparer.Ordinal))
            {
                if (string.Equals(city.CityId, dest, StringComparison.Ordinal)) continue;
                if (!ctx.Latest.TryGetValue(city.CityId, out var snapshot)) continue;
                var obs = ctx.Observation(snapshot);
                if (obs == null) continue;
                offers.Add(CityOffer(ctx, dest, snapshot.CityId, obs));
            }

            // World goods: through the destination's own world connections, then through any other city's it can reach.
            offers.AddRange(ctx.WorldOffers(dest));

            int? selected = null;
            for (var i = 0; i < offers.Count; i++)
            {
                if (!offers[i].Eligible) continue;
                if (selected == null || offers[i].LandedPrice!.Value < offers[selected.Value].LandedPrice!.Value) selected = i;
            }
            return (offers, selected);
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

            // Trade between the region's cities pays no customs. Scarcity raises the supplier's price. A weightless good
            // travels nowhere: no freight, no congestion, no path (so it puts nothing on a link).
            if (ctx.Good!.Weightless) return Price(offer, ctx.Good.ProducerPrice, ctx.PremiumOf(origin), 0, 0, tariff: 0);
            offer.Path = route.LinkIds.ToList();
            return Price(offer, ctx.Good.ProducerPrice, ctx.PremiumOf(origin), route.BaseCost, route.Congestion, tariff: 0);
        }

        // World offers: UnknownResource, then NoWorldGateway (connection or mode cost missing), then ModeIncompatible.
        // Through another city's connection, the goods also pay freight (and congestion) inland along the cheapest route.
        internal static Offer WorldOffer(QuoteContext ctx, WorldGateway gw, Route? inland = null)
        {
            var offer = new Offer { OriginKind = OriginKind.World, WorldGatewayEndpointKey = gw.EndpointKey, WorldGatewayCityId = gw.CityId };

            if (!ctx.Known) return Exclude(offer, ExcludedReason.UnknownResource);
            if (!ctx.Costs.TryGetValue(gw.Mode, out var cost) || !RouteGraph.EndpointCarries(ctx.Latest, gw.CityId, gw.EndpointKey, gw.Mode))
                return Exclude(offer, ExcludedReason.NoWorldGateway);
            if (!ctx.CarriedBy(gw.Mode)) return Exclude(offer, ExcludedReason.ModeIncompatible);
            var world = ctx.Good!.WorldPrice;
            // Weightless (office services, V-41): bought from the connection with no truck, no freight and no congestion.
            if (ctx.Good.Weightless) return Price(offer, world, scarcity: 0, 0, 0, tariff: ctx.TariffFor(world));

            var freight = cost.FixedCost + cost.CostPerKm * gw.DistanceKm;
            if (!Num.IsFinite(freight))
                throw new RegionStateException(new[] { $"worldGateways[{gw.CityId}/{gw.EndpointKey}]: freight cost overflows" });
            var congestion = freight * (ctx.Traffic.GatewayMultiplier(gw.CityId, gw.EndpointKey) - 1);
            if (inland != null)
            {
                offer.Path = inland.LinkIds.ToList();
                freight += inland.BaseCost;
                congestion += inland.Congestion;
            }
            // World goods pay customs; regional scarcity never applies to them.
            var priced = Price(offer, world, scarcity: 0, freight, congestion, tariff: ctx.TariffFor(world));
            if (inland != null) priced.Path = inland.LinkIds.ToList();
            return priced;
        }

        private static Offer Price(Offer offer, double producerPrice, double scarcity, double freight, double congestion, double tariff)
        {
            congestion = Math.Max(0, congestion); // a rounding difference never makes a route cheaper than normal
            var landed = producerPrice + scarcity + freight + congestion + tariff;
            if (!Num.IsFiniteNonNegative(tariff) || !Num.IsFiniteNonNegative(scarcity) || !Num.IsFinite(congestion))
                throw new RegionStateException(new[] { $"price parts out of range (scarcity {scarcity}, congestion {congestion}, tariff {tariff})" });
            if (!Num.IsFiniteNonNegative(landed))
                throw new RegionStateException(new[] { $"landed price is not finite and non-negative ({landed})" });

            offer.Eligible = true;
            offer.ExcludedReason = null;
            offer.ProducerPrice = producerPrice;
            offer.ScarcityPremium = scarcity;
            offer.Freight = freight;
            offer.Congestion = congestion;
            offer.Tariff = tariff;
            offer.LandedPrice = landed;
            return offer;
        }

        private static Offer Exclude(Offer offer, ExcludedReason reason)
        {
            offer.Eligible = false;
            offer.ExcludedReason = reason;
            offer.Path = new List<string>();
            offer.ProducerPrice = offer.ScarcityPremium = offer.Freight = offer.Congestion = offer.Tariff = offer.LandedPrice = null;
            return offer;
        }
    }

    /// <summary>Everything a quote needs for one good, worked out once: routes, the tariff and scarcity premiums.</summary>
    internal sealed class QuoteContext
    {
        private readonly Dictionary<(string From, string To), Route?> _routes = new Dictionary<(string, string), Route?>();
        private List<WorldGateway>? _gateways;
        private Dictionary<string, double> _premiums = new Dictionary<string, double>(StringComparer.Ordinal);

        private QuoteContext(RegionState state, string resourceId, TrafficState traffic, RouteGraph? graph)
        {
            State = state;
            Manifest = state.Manifest;
            ResourceId = resourceId;
            Traffic = traffic;
            Latest = state.Snapshots.ToDictionary(s => s.CityId, StringComparer.Ordinal);
            Graph = graph ?? new RouteGraph(Manifest, Latest, traffic.LinkMultiplier);
            Costs = Manifest.Parameters.ModeCosts.ToDictionary(c => c.Mode);
            Good = state.Good(resourceId);
            Tariff = PolicyEvaluator.TariffFor(Manifest, resourceId);
        }

        /// <param name="graph">The region's route graph at this traffic, shared by every good (step 9f, speed: it does not
        /// depend on the good; each good asks it only for the modes it can use). null = built here.</param>
        public static QuoteContext Create(RegionState state, string resourceId, TrafficState traffic, RouteGraph? graph = null)
        {
            var ctx = new QuoteContext(state, resourceId, traffic, graph);
            // Scarcity needs routes, the tariff and world offers, so it is solved last.
            ctx.Markets = ScarcityEvaluator.Solve(ctx);
            ctx._premiums = ctx.Markets.ToDictionary(x => x.CityId, x => x.Premium, StringComparer.Ordinal);
            return ctx;
        }

        public RegionState State { get; }
        public RegionManifest Manifest { get; }
        public string ResourceId { get; }
        public TrafficState Traffic { get; }
        public Dictionary<string, CitySnapshot> Latest { get; }
        public RouteGraph Graph { get; }
        public Dictionary<TransportMode, ModeCost> Costs { get; }
        public GoodDefinition? Good { get; }
        public ImportTariff? Tariff { get; }
        public IReadOnlyList<SupplierMarket> Markets { get; private set; } = Array.Empty<SupplierMarket>();

        public bool Known => Good != null;

        /// <summary>Whether the good can use a mode: a weightless good uses any (nothing physical moves).</summary>
        public bool CarriedBy(TransportMode mode) => Good != null && (Good.Weightless || Good.Modes.Contains(mode));

        private static readonly TransportMode[] AnyMode = (TransportMode[])System.Enum.GetValues(typeof(TransportMode));

        public ResourceObservation? Observation(CitySnapshot snapshot) =>
            snapshot.Resources.FirstOrDefault(r => string.Equals(r.ResourceId, ResourceId, StringComparison.Ordinal));

        /// <summary>Cheapest route in a mode the good can use (cached). null when none or the good is unknown.</summary>
        public Route? RouteBetween(string from, string to)
        {
            if (Good == null) return null;
            var key = (from, to);
            if (!_routes.TryGetValue(key, out var route)) _routes[key] = route = Graph.Cheapest(from, to, Good.Weightless ? AnyMode : Good.Modes);
            return route;
        }

        /// <summary>Every world connection, by city id then endpoint key (sorted once per context).</summary>
        private List<WorldGateway> Gateways => _gateways ??= Manifest.WorldGateways
            .OrderBy(g => g.CityId, StringComparer.Ordinal).ThenBy(g => g.EndpointKey, StringComparer.Ordinal).ToList();

        public IEnumerable<WorldGateway> GatewaysOf(string cityId) =>
            Gateways.Where(g => string.Equals(g.CityId, cityId, StringComparison.Ordinal));

        /// <summary>World offers for a city: through each of its own world connections (listed even when unusable, with
        /// the reason), then through each other city's connection it can reach.</summary>
        public List<Offer> WorldOffers(string dest)
        {
            var offers = GatewaysOf(dest).Select(g => LandedCostEngine.WorldOffer(this, g)).ToList();
            foreach (var gw in Gateways)
            {
                if (string.Equals(gw.CityId, dest, StringComparison.Ordinal)) continue;
                var inland = RouteBetween(gw.CityId, dest);
                if (inland == null) continue;
                var offer = LandedCostEngine.WorldOffer(this, gw, inland);
                if (offer.Eligible) offers.Add(offer);
            }
            return offers;
        }

        public double TariffFor(double worldPrice) => Tariff == null ? 0 : PolicyEvaluator.TariffPerUnit(Tariff, worldPrice);

        public double PremiumOf(string supplier) => _premiums.TryGetValue(supplier, out var p) ? p : 0;
    }
}
