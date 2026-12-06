using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Simulator
{
    /// <summary>One industry in one city: a number of companies making one good. Grouped, never individual companies.</summary>
    public sealed class IndustryState
    {
        public string IndustryId { get; set; } = "";
        public string Good { get; set; } = "";
        /// <summary>Companies in this industry. Fractional in the grouped model; rounded when reported.</summary>
        public double Companies { get; set; }
        /// <summary>Most one company here makes per day.</summary>
        public double CapacityPerCompany { get; set; }
        /// <summary>Most companies this city's industrial buildings can hold. 0 = no room for new ones.</summary>
        public double Space { get; set; }
        /// <summary>Output when selling at the producer price (the supply curve's anchor).</summary>
        public double BaseOutput { get; set; }
        public double Output { get; set; }

        public double Capacity => Companies * CapacityPerCompany;
    }

    /// <summary>What one city uses of one good per day: businesses (follows production) and households (reacts to price).</summary>
    public sealed class GoodUse
    {
        public string Good { get; set; } = "";
        public double BusinessUse { get; set; }
        /// <summary>Household use at the reference price, scaled by spending power.</summary>
        public double HouseholdBaseUse { get; set; }
        /// <summary>HouseholdBaseUse at the start.</summary>
        public double InitialHouseholdUse { get; set; }
        public double HouseholdUse { get; set; }
        /// <summary>The price households faced at the start: their use is measured against it.</summary>
        public double? ReferencePrice { get; set; }

        public double Total => BusinessUse + HouseholdUse;
    }

    /// <summary>
    /// How one city's businesses and households react to the prices they face, one period at a time. Constant
    /// elasticities around reference prices, with a lag and caps (settings: Economy, and each good's PriceSensitivity).
    /// SIMULATOR ONLY: in a real loaded city, CS2's own households and companies react, and the engine must never add a
    /// second reaction on top (the engine's demand stays fixed).
    /// </summary>
    public static class GoodsDynamics
    {
        /// <param name="buy">Applied price to buy each good (null = nothing reaches the city).</param>
        /// <param name="sell">Applied price the city sells each good at (null = it does not sell).</param>
        public static void Step(CityModel city, ModelParameters settings, Func<string, double?> buy, Func<string, double?> sell)
        {
            var r = settings.Economy;
            foreach (var use in city.Uses.Values)
            {
                var good = settings.Goods.FirstOrDefault(g => g.Id == use.Good);
                var basePrice = good?.ProducerPrice ?? 0;
                // Households face the import price when the city lacks the good, and its own selling price when it makes enough.
                var faced = city.Output(use.Good) >= use.Total ? (sell(use.Good) ?? buy(use.Good) ?? basePrice) : (buy(use.Good) ?? sell(use.Good) ?? basePrice);
                use.ReferencePrice ??= faced;
                var ratio = faced / Math.Max(use.ReferencePrice.Value, 1e-9);
                var wanted = use.HouseholdBaseUse * Math.Pow(Math.Max(ratio, 1e-9), -(good?.PriceSensitivity ?? 0));
                use.HouseholdUse += r.Adjustment * (wanted - use.HouseholdUse);
            }

            foreach (var ind in city.Industries.Values)
            {
                var capacity = ind.Capacity;
                if (capacity <= 0) { ind.Output = 0; continue; }
                var basePrice = settings.Goods.FirstOrDefault(g => g.Id == ind.Good)?.ProducerPrice ?? 0;
                var sellRatio = (sell(ind.Good) ?? basePrice) / Math.Max(basePrice, 1e-9);
                var wanted = Math.Min(capacity, ind.BaseOutput * Math.Pow(Math.Max(sellRatio, 1e-9), r.SupplyElasticity));
                var move = r.Adjustment * (wanted - ind.Output);
                var cap = r.MaxOutputStep * capacity;
                ind.Output = Math.Max(0, Math.Min(capacity, ind.Output + Math.Max(-cap, Math.Min(cap, move))));
            }
        }
    }
}
