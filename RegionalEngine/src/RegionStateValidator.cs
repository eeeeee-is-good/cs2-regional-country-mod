using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Engine
{
    /// <summary>
    /// Checks the engine needs before it can quote safely: ids are unique and known, and no number is NaN,
    /// infinite or negative where that would break the arithmetic or the route graph.
    /// </summary>
    public static class RegionStateValidator
    {
        public static List<string> Validate(RegionState state)
        {
            var p = new List<string>();
            var m = state.Manifest;

            if (m.Cities == null || m.Links == null || m.WorldGateways == null || m.Parameters == null
                || m.Parameters.ModeCosts == null || m.Parameters.Goods == null || m.Parameters.ImportTariffs == null || m.Parameters.Prices == null)
            {
                p.Add("manifest: a required list or object is null");
                return p;
            }

            var cityIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in m.Cities)
            {
                if (string.IsNullOrEmpty(c.CityId)) p.Add("cities: empty cityId");
                else if (!cityIds.Add(c.CityId)) p.Add($"cities[{c.CityId}]: duplicate cityId");
            }

            var linkIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var l in m.Links)
            {
                var id = l.LinkId ?? "";
                if (id.Length == 0) p.Add("links: empty linkId");
                else if (!linkIds.Add(id)) p.Add($"links[{id}]: duplicate linkId");
                if (l.A == null || l.B == null) { p.Add($"links[{id}]: missing endpoint"); continue; }
                if (!cityIds.Contains(l.A.CityId)) p.Add($"links[{id}]: unknown city {l.A.CityId}");
                if (!cityIds.Contains(l.B.CityId)) p.Add($"links[{id}]: unknown city {l.B.CityId}");
                if (string.Equals(l.A.CityId, l.B.CityId, StringComparison.Ordinal)) p.Add($"links[{id}]: both ends in the same city");
                if (!Num.IsFiniteNonNegative(l.DistanceKm)) p.Add($"links[{id}]: distanceKm must be finite and >= 0, got {l.DistanceKm}");
            }

            var gateways = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in m.WorldGateways)
            {
                var key = g.CityId + "/" + g.EndpointKey;
                if (!cityIds.Contains(g.CityId)) p.Add($"worldGateways[{key}]: unknown city");
                if (!gateways.Add(key)) p.Add($"worldGateways[{key}]: duplicate");
                if (!Num.IsFiniteNonNegative(g.DistanceKm)) p.Add($"worldGateways[{key}]: distanceKm must be finite and >= 0, got {g.DistanceKm}");
            }

            foreach (var group in m.Parameters.ModeCosts.GroupBy(c => c.Mode).Where(g => g.Count() > 1))
                p.Add($"modeCosts[{group.Key}]: duplicate mode");
            foreach (var c in m.Parameters.ModeCosts)
            {
                if (!Num.IsFiniteNonNegative(c.FixedCost)) p.Add($"modeCosts[{c.Mode}]: fixedCost must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(c.CostPerKm)) p.Add($"modeCosts[{c.Mode}]: costPerKm must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(c.CapacityPerDay)) p.Add($"modeCosts[{c.Mode}]: capacityPerDay must be finite and >= 0");
            }
            foreach (var l in m.Links.Where(l => l.CapacityPerDay != null && !Num.IsFiniteNonNegative(l.CapacityPerDay)))
                p.Add($"links[{l.LinkId}]: capacityPerDay must be finite and >= 0, or empty for the mode's default");
            foreach (var g in m.WorldGateways.Where(g => g.CapacityPerDay != null && !Num.IsFiniteNonNegative(g.CapacityPerDay)))
                p.Add($"worldGateways[{g.CityId}/{g.EndpointKey}]: capacityPerDay must be finite and >= 0, or empty for the mode's default");
            if (m.Parameters.Congestion is CongestionRule cr)
            {
                if (!Num.IsFiniteNonNegative(cr.Alpha)) p.Add("congestion.alpha must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(cr.Power)) p.Add("congestion.power must be finite and >= 0");
                if (!Num.IsFinite(cr.MaxMultiplier) || cr.MaxMultiplier < 1) p.Add("congestion.maxMultiplier must be finite and >= 1");
            }

            var priceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in m.Parameters.Goods)
            {
                if (string.IsNullOrEmpty(g.Id)) p.Add("goods: empty id");
                else if (!priceIds.Add(g.Id)) p.Add($"goods[{g.Id}]: duplicate");
                if (!Num.IsFiniteNonNegative(g.ProducerPrice)) p.Add($"goods[{g.Id}]: producerPrice must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(g.WorldPrice)) p.Add($"goods[{g.Id}]: worldPrice must be finite and >= 0");
                if (g.Modes == null) p.Add($"goods[{g.Id}]: modes is null");
            }
            if (!Num.IsFiniteNonNegative(m.Parameters.Prices.MaxStepFraction)) p.Add("prices.maxStepFraction must be finite and >= 0");

            var tariffResources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in m.Parameters.ImportTariffs)
            {
                if (!tariffResources.Add(t.ResourceId)) p.Add($"importTariffs[{t.ResourceId}]: more than one tariff for this resource");
                if (!Num.IsFiniteNonNegative(t.AdValoremPercent)) p.Add($"importTariffs[{t.ResourceId}]: adValoremPercent must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(t.SpecificPerUnit)) p.Add($"importTariffs[{t.ResourceId}]: specificPerUnit must be finite and >= 0");
            }
            if (m.Parameters.Scarcity is ScarcityRule sr)
            {
                if (!Num.IsFiniteNonNegative(sr.PremiumSlope)) p.Add("scarcity.premiumSlope must be finite and >= 0");
                if (!Num.IsFiniteNonNegative(sr.MaxPremium)) p.Add("scarcity.maxPremium must be finite and >= 0");
            }

            var snapshotCities = new HashSet<string>(StringComparer.Ordinal);
            foreach (var s in state.Snapshots)
            {
                var id = s.CityId ?? "";
                if (!snapshotCities.Add(id)) p.Add($"snapshots[{id}]: more than one latest snapshot for this city");
                if (!cityIds.Contains(id)) p.Add($"snapshots[{id}]: city is not in the manifest");
                if (s.Resources == null || s.OutsideConnections == null) { p.Add($"snapshots[{id}]: null list"); continue; }

                var resIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var r in s.Resources)
                {
                    if (!resIds.Add(r.ResourceId)) p.Add($"snapshots[{id}].resources[{r.ResourceId}]: duplicate");
                    if (!Num.IsFiniteNonNegative(r.RealizedOutputPerGameDay)) p.Add($"snapshots[{id}].resources[{r.ResourceId}]: realizedOutputPerGameDay must be null or finite >= 0");
                    if (!Num.IsFiniteNonNegative(r.InputUsePerGameDay)) p.Add($"snapshots[{id}].resources[{r.ResourceId}]: inputUsePerGameDay must be null or finite >= 0");
                    if (!Num.IsFiniteNonNegative(r.CapacityEstimatePerGameDay)) p.Add($"snapshots[{id}].resources[{r.ResourceId}]: capacityEstimatePerGameDay must be null or finite >= 0");
                }

                var ocKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (var oc in s.OutsideConnections)
                    if (!ocKeys.Add(oc.EndpointKey)) p.Add($"snapshots[{id}].outsideConnections[{oc.EndpointKey}]: duplicate endpointKey");
            }

            return p;
        }
    }
}
