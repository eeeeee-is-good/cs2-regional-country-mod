using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>How busy one link is: goods per day on it (all goods, both directions, plus other traffic such as
    /// commuters), its capacity, and the freight multiplier that follows (1 = quiet).</summary>
    public sealed class LinkLoad
    {
        public string LinkId { get; set; } = "";
        public double Flow { get; set; }
        /// <summary>The part of Flow that is not goods (commuters).</summary>
        public double OtherTraffic { get; set; }
        public double Capacity { get; set; }
        public double Multiplier { get; set; } = 1;
    }

    /// <summary>How busy one world connection is: imports per day through it.</summary>
    public sealed class GatewayLoad
    {
        public string CityId { get; set; } = "";
        public string EndpointKey { get; set; } = "";
        public double Flow { get; set; }
        public double Capacity { get; set; }
        public double Multiplier { get; set; } = 1;
    }

    /// <summary>Where a city gets a good: the share of its need bought from one source (a city, or a world connection).</summary>
    public sealed class SourceShare
    {
        public string? FromCityId { get; set; }
        public string? WorldGatewayEndpointKey { get; set; }
        /// <summary>The city whose world connection the goods come through.</summary>
        public string? WorldGatewayCityId { get; set; }
        public double Share { get; set; }
    }

    /// <summary>The region's traffic: how busy every link and world connection is, and where each city buys each good.</summary>
    public sealed class TrafficState
    {
        /// <summary>By link id.</summary>
        public SortedDictionary<string, LinkLoad> Links { get; } = new SortedDictionary<string, LinkLoad>(StringComparer.Ordinal);
        /// <summary>By "cityId/endpointKey".</summary>
        public SortedDictionary<string, GatewayLoad> Gateways { get; } = new SortedDictionary<string, GatewayLoad>(StringComparer.Ordinal);
        /// <summary>By "cityId/good": the shares add up to 1 for a city that buys.</summary>
        public SortedDictionary<string, List<SourceShare>> Sources { get; } = new SortedDictionary<string, List<SourceShare>>(StringComparer.Ordinal);
        /// <summary>By "cityId/good": what other cities in the region buy from this city per day.</summary>
        public SortedDictionary<string, double> RegionalSales { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);

        public double LinkMultiplier(string linkId) => Links.TryGetValue(linkId, out var l) ? l.Multiplier : 1;
        public double GatewayMultiplier(string cityId, string endpointKey) =>
            Gateways.TryGetValue(cityId + "/" + endpointKey, out var g) ? g.Multiplier : 1;
        public IReadOnlyList<SourceShare> SourcesOf(string cityId, string good) =>
            Sources.TryGetValue(cityId + "/" + good, out var s) ? s : (IReadOnlyList<SourceShare>)Array.Empty<SourceShare>();
        public double SalesOf(string cityId, string good) => RegionalSales.TryGetValue(cityId + "/" + good, out var s) ? s : 0;
    }

    /// <summary>
    /// Works out flows and congestion together (settings: congestion, link and mode capacities). Each round, every city
    /// with a shortage buys it from its cheapest offer at the current freight; that puts goods on the links of the route
    /// (or through the world connection); freight is recalculated from how busy each link is. Rounds are averaged
    /// (method of successive averages), so flows settle where the routes in use cost about the same, and a city may end
    /// up buying from more than one source. A fixed number of rounds in a fixed order: deterministic.
    /// Without congestion, one round: the flows are reported and nothing gets dearer.
    /// Weightless goods (step 9d) are bought like the others but put nothing on a link or world connection; local goods
    /// are not traded at all.
    /// </summary>
    public static class TrafficSolver
    {
        public const int Rounds = 40;

        public static double Multiplier(CongestionRule? rule, double flow, double capacity)
        {
            if (rule == null || flow <= 0) return 1;
            if (capacity <= 0) return rule.MaxMultiplier;
            return Math.Min(rule.MaxMultiplier, 1 + rule.Alpha * Math.Pow(flow / capacity, rule.Power));
        }

        internal static TrafficState Solve(RegionState state)
        {
            var m = state.Manifest;
            var rule = m.Parameters.Congestion;
            var costs = m.Parameters.ModeCosts.ToDictionary(c => c.Mode);
            double ModeCapacity(TransportMode mode) => costs.TryGetValue(mode, out var c) ? c.CapacityPerDay : 0;

            var traffic = new TrafficState();
            foreach (var l in m.Links)
                traffic.Links[l.LinkId] = new LinkLoad
                {
                    LinkId = l.LinkId, Capacity = l.CapacityPerDay ?? ModeCapacity(l.Mode),
                    OtherTraffic = state.ExtraLinkLoad.TryGetValue(l.LinkId, out var extra) ? Math.Max(0, extra) : 0,
                };
            foreach (var g in m.WorldGateways)
                traffic.Gateways[g.CityId + "/" + g.EndpointKey] = new GatewayLoad
                {
                    CityId = g.CityId, EndpointKey = g.EndpointKey, Capacity = g.CapacityPerDay ?? ModeCapacity(g.Mode),
                };

            var goods = m.Parameters.Goods.Select(g => g.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var latestById = state.Snapshots.ToDictionary(s => s.CityId, StringComparer.Ordinal);
            var sources = new SortedDictionary<string, SortedDictionary<string, double>>(StringComparer.Ordinal);
            var rounds = rule == null ? 1 : Rounds;
            foreach (var l in traffic.Links.Values) { l.Flow = l.OtherTraffic; l.Multiplier = Multiplier(rule, l.Flow, l.Capacity); }
            for (var k = 1; k <= rounds; k++)
            {
                var linkFlow = traffic.Links.ToDictionary(kv => kv.Key, kv => kv.Value.OtherTraffic, StringComparer.Ordinal);
                var gatewayFlow = traffic.Gateways.Keys.ToDictionary(id => id, _ => 0.0, StringComparer.Ordinal);
                var chosen = new SortedDictionary<string, string>(StringComparer.Ordinal);
                // This round's routes at the current freight, shared by every good (they depend only on the links).
                var graph = new RouteGraph(m, latestById, traffic.LinkMultiplier);

                foreach (var good in goods)
                {
                    var ctx = QuoteContext.Create(state, good, traffic, graph);
                    if (!ctx.Known || ctx.Good!.Local) continue;   // a local good is never traded
                    foreach (var city in m.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal))
                    {
                        if (!ctx.Latest.TryGetValue(city, out var snapshot)) continue;
                        var obs = ctx.Observation(snapshot);
                        if (obs == null || !(DemandRule.Deficit(obs) is double need) || need <= 0) continue;
                        var (offers, selected) = LandedCostEngine.BuildOffers(ctx, city);
                        if (selected is not int i) continue;
                        var o = offers[i];
                        foreach (var id in o.Path) linkFlow[id] += need;
                        // A weightless good has no path and takes no room at a world connection (V-41).
                        if (o.OriginKind == OriginKind.World && !ctx.Good.Weightless) gatewayFlow[o.WorldGatewayCityId + "/" + o.WorldGatewayEndpointKey] += need;
                        chosen[city + "/" + good] = o.OriginKind == OriginKind.City ? "city:" + o.OriginCityId : "world:" + o.WorldGatewayCityId + "/" + o.WorldGatewayEndpointKey;
                    }
                }

                // Average this round into the running flows, then recalculate how busy each link is.
                var step = 1.0 / k;
                foreach (var l in traffic.Links.Values)
                {
                    l.Flow += step * (linkFlow[l.LinkId] - l.Flow);
                    l.Multiplier = Multiplier(rule, l.Flow, l.Capacity);
                }
                foreach (var kv in traffic.Gateways)
                {
                    kv.Value.Flow += step * (gatewayFlow[kv.Key] - kv.Value.Flow);
                    kv.Value.Multiplier = Multiplier(rule, kv.Value.Flow, kv.Value.Capacity);
                }
                foreach (var key in sources.Keys.Union(chosen.Keys).ToList())
                {
                    if (!sources.TryGetValue(key, out var shares)) sources[key] = shares = new SortedDictionary<string, double>(StringComparer.Ordinal);
                    foreach (var s in shares.Keys.ToList()) shares[s] *= 1 - step;
                    if (chosen.TryGetValue(key, out var source)) shares[source] = (shares.TryGetValue(source, out var v) ? v : 0) + step;
                }
            }

            foreach (var kv in sources)
            {
                var total = kv.Value.Values.Sum();
                if (total <= 0) continue;
                traffic.Sources[kv.Key] = kv.Value.Where(s => s.Value > 1e-9).Select(s => new SourceShare
                {
                    FromCityId = s.Key.StartsWith("city:", StringComparison.Ordinal) ? s.Key.Substring(5) : null,
                    WorldGatewayCityId = s.Key.StartsWith("world:", StringComparison.Ordinal) ? s.Key.Substring(6, s.Key.IndexOf('/', 6) - 6) : null,
                    WorldGatewayEndpointKey = s.Key.StartsWith("world:", StringComparison.Ordinal) ? s.Key.Substring(s.Key.IndexOf('/', 6) + 1) : null,
                    Share = s.Value / total,
                }).ToList();
            }

            // What each city sells to the others: every buyer's need, split over its sources. A weightless good (step 9d)
            // costs the same from every seller in reach (no freight), so what a buyer takes from the region is spread over
            // the sellers it can reach in proportion to their spare, rather than given to the first in id order.
            var latest = state.Snapshots.ToDictionary(s => s.CityId, StringComparer.Ordinal);
            var contexts = new Dictionary<string, QuoteContext>(StringComparer.Ordinal);
            RouteGraph? finalGraph = null;
            foreach (var kv in traffic.Sources)
            {
                var slash = kv.Key.LastIndexOf('/');
                var (buyer, good) = (kv.Key.Substring(0, slash), kv.Key.Substring(slash + 1));
                var obs = latest.TryGetValue(buyer, out var snap) ? snap.Resources.FirstOrDefault(r => r.ResourceId == good) : null;
                if (obs == null || !(DemandRule.Deficit(obs) is double need) || need <= 0) continue;
                if (state.Good(good)?.Weightless == true)
                {
                    finalGraph ??= new RouteGraph(m, latestById, traffic.LinkMultiplier);
                    if (!contexts.TryGetValue(good, out var ctx)) contexts[good] = ctx = QuoteContext.Create(state, good, traffic, finalGraph);
                    var fromRegion = kv.Value.Where(s => s.FromCityId != null).Sum(s => s.Share) * need;
                    var sellers = m.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal)
                        .Where(c => c != buyer && latest.ContainsKey(c) && ctx.RouteBetween(c, buyer) != null)
                        .Select(c => (City: c, Spare: ctx.Observation(latest[c]) is ResourceObservation o && SupplyRule.Evaluate(o).ExcludedReason == null
                                                          ? SupplyRule.Evaluate(o).EffectiveOfferPerGameDay ?? 0 : 0))
                        .Where(x => x.Spare > 0).ToList();
                    var spare = sellers.Sum(x => x.Spare);
                    foreach (var (seller, s) in sellers)
                    {
                        var key = seller + "/" + good;
                        traffic.RegionalSales[key] = (traffic.RegionalSales.TryGetValue(key, out var v) ? v : 0) + fromRegion * s / spare;
                    }
                    continue;
                }
                foreach (var share in kv.Value.Where(s => s.FromCityId != null))
                {
                    var key = share.FromCityId + "/" + good;
                    traffic.RegionalSales[key] = (traffic.RegionalSales.TryGetValue(key, out var v) ? v : 0) + share.Share * need;
                }
            }
            return traffic;
        }
    }
}
