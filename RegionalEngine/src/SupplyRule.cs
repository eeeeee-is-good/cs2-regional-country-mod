using System;
using Regions.Contracts;

namespace Regions.Engine
{
    public sealed class SupplyAssessment
    {
        public SupplyAssessment(ExcludedReason? excludedReason, double? effectiveOfferPerGameDay, string note)
        {
            ExcludedReason = excludedReason;
            EffectiveOfferPerGameDay = effectiveOfferPerGameDay;
            Note = note;
        }

        /// <summary>null when the city can sell.</summary>
        public ExcludedReason? ExcludedReason { get; }
        /// <summary>Spare per game day; null when it cannot be worked out.</summary>
        public double? EffectiveOfferPerGameDay { get; }
        /// <summary>A short explanation for the sandbox.</summary>
        public string Note { get; }
    }

    /// <summary>
    /// What a city has spare to sell, per game day. A figure is used when known and ignored when not:
    ///
    ///   output or local use unknown   UnknownSupply (null is never zero)
    ///   spare = output - use, capped by capacity when capacity is known
    ///   spare &lt;= 0                    NoSupply
    /// </summary>
    public static class SupplyRule
    {
        public static SupplyAssessment Evaluate(ResourceObservation o)
        {
            if (o.RealizedOutputPerGameDay is not double output)
                return new SupplyAssessment(ExcludedReason.UnknownSupply, null, "output not known");
            if (o.InputUsePerGameDay is not double use)
                return new SupplyAssessment(ExcludedReason.UnknownSupply, null, "local use not known");

            var spare = output - use;
            var note = "spare = output - local use";
            if (o.CapacityEstimatePerGameDay is double capacity && capacity < spare)
            {
                spare = capacity;
                note = "spare capped by capacity";
            }
            return spare <= 0
                ? new SupplyAssessment(ExcludedReason.NoSupply, spare, "uses all it makes")
                : new SupplyAssessment(null, spare, note);
        }
    }

    /// <summary>What a city needs from others per game day: use - output when both are known, else null (unknown).</summary>
    public static class DemandRule
    {
        public static double? Deficit(ResourceObservation o)
        {
            if (o.RealizedOutputPerGameDay is not double output || o.InputUsePerGameDay is not double use) return null;
            return Math.Max(0, use - output);
        }
    }
}
