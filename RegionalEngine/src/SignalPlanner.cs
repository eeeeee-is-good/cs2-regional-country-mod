using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    public enum SignalStatus
    {
        /// <summary>First period with a target: the applied price starts at the target (nothing was applied before).</summary>
        New,
        /// <summary>Applied equals target.</summary>
        Settled,
        /// <summary>Applied is stepping toward the target.</summary>
        Moving,
        /// <summary>The city is not active (unloaded): its applied price is frozen.</summary>
        Frozen,
        /// <summary>No target this period (nothing reaches the city, or it does not sell): the last applied price is kept.</summary>
        NoTarget,
    }

    /// <summary>One price channel: the instantaneous target from the engine and the gradual applied price.</summary>
    public sealed class PriceSignal
    {
        public double? Target { get; set; }
        public double? Applied { get; set; }
        public SignalStatus Status { get; set; }
    }

    /// <summary>The signals for one (city, resource).</summary>
    public sealed class CitySignal
    {
        public string CityId { get; set; } = "";
        public string ResourceId { get; set; } = "";
        /// <summary>What the city pays to buy: the landed price of its selected offer.</summary>
        public PriceSignal Buy { get; set; } = new PriceSignal();
        /// <summary>What a producing city sells at, at its gate: base price plus any scarcity premium, or what exporting
        /// fetches when part of its surplus finds no buyer in the region (the average of the two over its output). Null
        /// target for non-producers.</summary>
        public PriceSignal Sell { get; set; } = new PriceSignal();
    }

    /// <summary>Applied price state of a region. Kept in the region folder, never in a save.</summary>
    public sealed class SignalState
    {
        public int Period { get; set; }
        /// <summary>Sorted by (CityId, ResourceId) ordinal.</summary>
        public List<CitySignal> Signals { get; set; } = new List<CitySignal>();
    }

    /// <summary>
    /// The quote is the instantaneous *target*; the *applied* price follows it at a bounded rate, one region period at
    /// a time (never tied to a city clock):
    ///
    ///   applied(t+1) = applied(t) + clamp(target(t+1) - applied(t), +-maxStep),  maxStep = MaxStepFraction x producer price
    ///
    /// Only active (loaded) cities move. An inactive city keeps its applied price and, when active again, converges from
    /// there. Pure and deterministic: the same previous state and region give the same next state.
    /// </summary>
    public static class SignalPlanner
    {
        /// <param name="active">Cities that are loaded this period; null means all.</param>
        public static SignalState Step(SignalState? previous, RegionState state, LandedCostEngine engine, ISet<string>? active = null)
        {
            var m = state.Manifest;
            var rule = m.Parameters.Prices;
            if (!Num.IsFiniteNonNegative(rule.MaxStepFraction)) throw new RegionStateException(new[] { "prices.maxStepFraction must be finite and >= 0" });
            var prev = (previous?.Signals ?? new List<CitySignal>())
                .ToDictionary(s => s.CityId + "\u0000" + s.ResourceId, StringComparer.Ordinal);
            var latest = state.Snapshots.ToDictionary(s => s.CityId, StringComparer.Ordinal);
            var next = new SignalState { Period = (previous?.Period ?? 0) + 1 };

            var resources = m.Parameters.Goods.Select(g => g.Id)
                .Concat(state.Snapshots.SelectMany(s => s.Resources.Select(r => r.ResourceId)))
                .Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();

            foreach (var resourceId in resources)
            {
                var price = state.Good(resourceId);
                var basePrice = price?.ProducerPrice ?? 0;
                var maxStep = rule.MaxStepFraction * basePrice;
                var markets = engine.Markets(state, resourceId).ToDictionary(x => x.CityId, StringComparer.Ordinal);
                var traffic = engine.Traffic(state);

                foreach (var city in m.Cities.Select(c => c.CityId).OrderBy(x => x, StringComparer.Ordinal))
                {
                    if (price?.Local == true)
                    {
                        // A local good (the shops' services) is not traded: no price to buy it from elsewhere or to sell it
                        // at; its users pay the producer price.
                        prev.TryGetValue(city + "\u0000" + resourceId, out var kept);
                        var on = active == null || active.Contains(city);
                        next.Signals.Add(new CitySignal
                        {
                            CityId = city, ResourceId = resourceId,
                            Buy = Move(kept?.Buy, null, maxStep, on), Sell = Move(kept?.Sell, null, maxStep, on),
                        });
                        continue;
                    }
                    var q = engine.Quote(state, new QuoteRequest { DestCityId = city, ResourceId = resourceId });
                    double? buyTarget = q.SelectedOfferIndex is int i ? q.Offers[i].LandedPrice : null;
                    double? sellTarget = markets.TryGetValue(city, out var market) ? market.GatePrice
                        : price != null && IsSurplusSupplier(latest, city, resourceId) ? basePrice : (double?)null;
                    // Surplus no city in the region buys is exported: the world always buys, at the good's fixed export
                    // price (no freight taken off, as in CS2). The city's selling price is the average over what it sells:
                    // what the region buys at its gate price, the unsold rest at the export price. With the default export
                    // price (the producer price) a surplus sells at the usual price; with a lower one, the more it exports
                    // the less it earns per unit, and the less it makes (its margin, not a cap). A city with no export
                    // route makes only what the region buys (ModRuntime.Sellable).
                    var unsold = sellTarget != null ? Unsold(latest, traffic, city, resourceId, market?.Load) : 0;
                    if (unsold > 0 && engine.WorldExportPrice(state, city, resourceId) is double export)
                        sellTarget = Blend(latest, city, resourceId, unsold, sellTarget!.Value, export);

                    prev.TryGetValue(city + "\u0000" + resourceId, out var before);
                    var isActive = active == null || active.Contains(city);
                    var signal = new CitySignal
                    {
                        CityId = city,
                        ResourceId = resourceId,
                        Buy = Move(before?.Buy, buyTarget, maxStep, isActive),
                        Sell = Move(before?.Sell, sellTarget, maxStep, isActive),
                    };
                    next.Signals.Add(signal);
                }
            }
            return next;
        }

        /// <summary>A city's surplus of a good that no other city in the region buys, per day. With scarcity pricing, what
        /// its market says the region leans on it for (<paramref name="marketLoad"/>) counts as sold too: the flows are
        /// averaged over the traffic solver's rounds and can split a buyer between this city and the world on a busy
        /// road, while the market clears on the whole demand. A supplier its buyers overload has nothing unsold.</summary>
        public static double Unsold(IReadOnlyDictionary<string, CitySnapshot> latest, TrafficState traffic, string city, string resourceId,
                                    double? marketLoad = null)
        {
            if (!latest.TryGetValue(city, out var snapshot)) return 0;
            var obs = snapshot.Resources.FirstOrDefault(r => r.ResourceId == resourceId);
            if (obs?.RealizedOutputPerGameDay is not double output || obs.InputUsePerGameDay is not double use) return 0;
            var unsold = output - use - Math.Max(traffic.SalesOf(city, resourceId), marketLoad ?? 0);
            return unsold > 1e-6 * Math.Max(1, output) ? unsold : 0;
        }

        /// <summary>Average selling price over a city's output: what the region buys at <paramref name="gate"/>, the
        /// unsold rest exported at <paramref name="export"/>.</summary>
        private static double Blend(IReadOnlyDictionary<string, CitySnapshot> latest, string city, string resourceId, double unsold, double gate, double export)
        {
            var output = latest[city].Resources.First(r => r.ResourceId == resourceId).RealizedOutputPerGameDay!.Value;
            return output > 0 ? (gate * (output - unsold) + export * unsold) / output : gate;
        }

        private static bool IsSurplusSupplier(IReadOnlyDictionary<string, CitySnapshot> latest, string city, string resourceId)
        {
            if (!latest.TryGetValue(city, out var snapshot)) return false;
            var obs = snapshot.Resources.FirstOrDefault(r => r.ResourceId == resourceId);
            return obs != null && SupplyRule.Evaluate(obs).ExcludedReason == null;
        }

        private static PriceSignal Move(PriceSignal? before, double? target, double maxStep, bool active)
        {
            var previous = before?.Applied;
            if (!active)
                return new PriceSignal { Target = target, Applied = previous, Status = SignalStatus.Frozen };
            if (target == null)
                return new PriceSignal { Target = null, Applied = previous, Status = SignalStatus.NoTarget };
            if (previous == null)
                return new PriceSignal { Target = target, Applied = target, Status = SignalStatus.New };

            var gap = target.Value - previous.Value;
            var step = Math.Max(-maxStep, Math.Min(maxStep, gap));
            var applied = Math.Abs(gap) <= maxStep ? target.Value : previous.Value + step;
            return new PriceSignal { Target = target, Applied = applied, Status = applied == target.Value ? SignalStatus.Settled : SignalStatus.Moving };
        }
    }
}
