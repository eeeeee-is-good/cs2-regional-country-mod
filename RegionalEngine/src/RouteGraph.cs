using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>A cheapest path: link ids in traversal order, the summed freight, and the part of it due to congestion.</summary>
    public sealed class Route
    {
        public Route(double cost, double baseCost, IReadOnlyList<string> linkIds) { Cost = cost; BaseCost = baseCost; LinkIds = linkIds; }
        /// <summary>Freight including congestion.</summary>
        public double Cost { get; }
        /// <summary>Freight at normal cost.</summary>
        public double BaseCost { get; }
        public double Congestion => Cost - BaseCost;
        public IReadOnlyList<string> LinkIds { get; }
    }

    /// <summary>
    /// Directed city graph built from the region's links. A link is usable only if: it is not broken; its mode has a
    /// cost; and both ends are, in their city's latest snapshot, a transport outside connection that lists the link's
    /// mode. Utility connections never carry goods.
    /// Freight per link = fixedCost + costPerKm x distanceKm, charged once per link traversed.
    /// </summary>
    public sealed class RouteGraph
    {
        private readonly List<Edge> _edges = new List<Edge>();
        /// <summary>Usable edges by the city they leave, in the order of _edges (link id, A to B before B to A).</summary>
        private readonly Dictionary<string, List<Edge>> _out = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        /// <summary>Cheapest paths from one city to every city it reaches, by (from, modes as a bit mask); null when a path
        /// cost overflowed on the way (then each query is searched on its own, as before, so it fails exactly as before).</summary>
        private readonly Dictionary<(string From, int Modes), Dictionary<string, Label>?> _trees = new Dictionary<(string, int), Dictionary<string, Label>?>();

        private sealed class Edge
        {
            public Edge(string from, string to, string linkId, TransportMode mode, double cost, double baseCost)
            { From = from; To = to; LinkId = linkId; Mode = mode; Cost = cost; BaseCost = baseCost; }
            public string From { get; }
            public string To { get; }
            public string LinkId { get; }
            public TransportMode Mode { get; }
            public double Cost { get; }
            public double BaseCost { get; }
        }

        /// <param name="multiplier">Congestion multiplier of a link by id (1 = quiet); null = no congestion.</param>
        public RouteGraph(RegionManifest manifest, IReadOnlyDictionary<string, CitySnapshot> latest, Func<string, double>? multiplier = null)
        {
            var costs = manifest.Parameters.ModeCosts.ToDictionary(c => c.Mode);
            foreach (var link in manifest.Links.OrderBy(l => l.LinkId, StringComparer.Ordinal))
            {
                if (!LinkUsable(link, costs, latest)) continue;
                var c = costs[link.Mode];
                var baseCost = c.FixedCost + c.CostPerKm * link.DistanceKm;
                var cost = baseCost * (multiplier?.Invoke(link.LinkId) ?? 1);
                if (!Num.IsFinite(cost))
                    throw new RegionStateException(new[] { $"links[{link.LinkId}]: freight cost overflows (distance {link.DistanceKm} km)" });

                _edges.Add(new Edge(link.A.CityId, link.B.CityId, link.LinkId, link.Mode, cost, baseCost));
                if (link.Bidirectional)
                    _edges.Add(new Edge(link.B.CityId, link.A.CityId, link.LinkId, link.Mode, cost, baseCost));
            }
            foreach (var e in _edges)
            {
                if (!_out.TryGetValue(e.From, out var list)) _out[e.From] = list = new List<Edge>();
                list.Add(e);
            }
        }

        /// <summary>The link usability rule described on this class.</summary>
        public static bool LinkUsable(LinkEntry link, IReadOnlyDictionary<TransportMode, ModeCost> costs, IReadOnlyDictionary<string, CitySnapshot> latest) =>
            !link.Broken
            && costs.ContainsKey(link.Mode)
            && EndpointCarries(latest, link.A.CityId, link.A.EndpointKey, link.Mode)
            && EndpointCarries(latest, link.B.CityId, link.B.EndpointKey, link.Mode);

        /// <summary>True if the city's latest snapshot has a Transport connection with this key that lists the mode.</summary>
        public static bool EndpointCarries(IReadOnlyDictionary<string, CitySnapshot> latest, string cityId, string endpointKey, TransportMode mode)
        {
            if (!latest.TryGetValue(cityId, out var snapshot)) return false;
            foreach (var oc in snapshot.OutsideConnections)
            {
                if (!string.Equals(oc.EndpointKey, endpointKey, StringComparison.Ordinal)) continue;
                return oc.Kind == ConnectionKind.Transport
                    && oc.TransportModes != null && oc.TransportModes.Contains(mode);
            }
            return false;
        }

        /// <summary>
        /// Cheapest path from <paramref name="from"/> to <paramref name="to"/> using only the given modes, or null.
        /// Dijkstra over cities (all costs are finite and non-negative, so it terminates on any graph,
        /// including cycles and zero-cost links). Ties are broken by the ordinal link-id sequence, so the
        /// result never depends on input order.
        /// Step 9f (speed): the search from a city runs once to every city it reaches and is kept, so asking for many
        /// destinations from the same city costs one search. The labels are those of a search stopped at the destination
        /// (Dijkstra's labels are final once a city is taken, and extending a path never makes it compare lower), so
        /// every route is exactly what it was.
        /// </summary>
        public Route? Cheapest(string from, string to, IReadOnlyCollection<TransportMode> modes)
        {
            var key = (from, Mask(modes));
            Dictionary<string, Label>? tree;
            lock (_trees)
            {
                if (!_trees.TryGetValue(key, out tree)) _trees[key] = tree = Tree(from, modes);
            }
            if (tree == null) return Search(from, to, modes);
            return tree.TryGetValue(to, out var label) ? new Route(label.Cost, label.BaseCost, label.Path) : null;
        }

        private static int Mask(IReadOnlyCollection<TransportMode> modes)
        {
            var mask = 0;
            foreach (var m in modes) mask |= 1 << (int)m;
            return mask;
        }

        /// <summary>Every city reachable from <paramref name="from"/> with its cheapest label: the search below, run to the
        /// end. null if a path cost overflows on the way.</summary>
        private Dictionary<string, Label>? Tree(string from, IReadOnlyCollection<TransportMode> modes)
        {
            var best = new Dictionary<string, Label>(StringComparer.Ordinal) { [from] = new Label(0, 0, new List<string>()) };
            var done = new Dictionary<string, Label>(StringComparer.Ordinal);
            while (true)
            {
                string? u = null;
                Label? lu = null;
                foreach (var kv in best)
                {
                    if (lu == null) { u = kv.Key; lu = kv.Value; continue; }
                    var cmp = Compare(kv.Value, lu);
                    if (cmp < 0 || (cmp == 0 && string.CompareOrdinal(kv.Key, u) < 0)) { u = kv.Key; lu = kv.Value; }
                }
                if (u == null || lu == null) return done;
                best.Remove(u);
                done[u] = lu;
                if (!_out.TryGetValue(u, out var edges)) continue;
                foreach (var e in edges)
                {
                    if (done.ContainsKey(e.To) || !modes.Contains(e.Mode)) continue;
                    var cost = lu.Cost + e.Cost;
                    if (!Num.IsFinite(cost)) return null;
                    var cand = new Label(cost, lu.BaseCost + e.BaseCost, new List<string>(lu.Path) { e.LinkId });
                    if (!best.TryGetValue(e.To, out var cur) || Compare(cand, cur) < 0) best[e.To] = cand;
                }
            }
        }

        /// <summary>The search for one destination, stopped when it is reached (used when a full search overflows, so it
        /// fails exactly where it always did).</summary>
        private Route? Search(string from, string to, IReadOnlyCollection<TransportMode> modes)
        {
            var best = new Dictionary<string, Label>(StringComparer.Ordinal) { [from] = new Label(0, 0, new List<string>()) };
            var done = new HashSet<string>(StringComparer.Ordinal);

            while (true)
            {
                string? u = null;
                Label? lu = null;
                foreach (var kv in best)
                {
                    if (done.Contains(kv.Key)) continue;
                    if (lu == null) { u = kv.Key; lu = kv.Value; continue; }
                    var cmp = Compare(kv.Value, lu);
                    if (cmp < 0 || (cmp == 0 && string.CompareOrdinal(kv.Key, u) < 0)) { u = kv.Key; lu = kv.Value; }
                }

                if (u == null || lu == null) return null;
                if (string.Equals(u, to, StringComparison.Ordinal)) return new Route(lu.Cost, lu.BaseCost, lu.Path);
                done.Add(u);

                foreach (var e in _edges)
                {
                    if (!string.Equals(e.From, u, StringComparison.Ordinal) || done.Contains(e.To) || !modes.Contains(e.Mode)) continue;
                    var cost = lu.Cost + e.Cost;
                    if (!Num.IsFinite(cost))
                        throw new RegionStateException(new[] { $"path cost overflows at link {e.LinkId}" });
                    var cand = new Label(cost, lu.BaseCost + e.BaseCost, new List<string>(lu.Path) { e.LinkId });
                    if (!best.TryGetValue(e.To, out var cur) || Compare(cand, cur) < 0) best[e.To] = cand;
                }
            }
        }

        private sealed class Label
        {
            public Label(double cost, double baseCost, List<string> path) { Cost = cost; BaseCost = baseCost; Path = path; }
            public double Cost { get; }
            public double BaseCost { get; }
            public List<string> Path { get; }
        }

        private static int Compare(Label a, Label b)
        {
            var c = a.Cost.CompareTo(b.Cost);
            if (c != 0) return c;
            for (var i = 0; i < Math.Min(a.Path.Count, b.Path.Count); i++)
            {
                c = string.CompareOrdinal(a.Path[i], b.Path[i]);
                if (c != 0) return c;
            }
            return a.Path.Count.CompareTo(b.Path.Count);
        }
    }
}
