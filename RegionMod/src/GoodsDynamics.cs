using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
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
        /// <summary>What its inputs cost per unit made at the start: output follows changes from it.</summary>
        public double? ReferenceInputCost { get; set; }
        public double Output { get; set; }

        public double Capacity => Companies * CapacityPerCompany;
    }

    /// <summary>What one city uses of one good per day: other businesses (fixed), the city's own industries that use it as
    /// an input (follows their output), and households (react to price).</summary>
    public sealed class GoodUse
    {
        public string Good { get; set; } = "";
        /// <summary>Use by businesses the model does not simulate; fixed apart from changes made during play.</summary>
        public double BusinessUse { get; set; }
        /// <summary>Use by the city's own industries as an input (settings: industries' inputsPerUnit).</summary>
        public double ChainUse { get; set; }
        /// <summary>Household use at the reference price, scaled by spending power.</summary>
        public double HouseholdBaseUse { get; set; }
        /// <summary>HouseholdBaseUse at the start.</summary>
        public double InitialHouseholdUse { get; set; }
        public double HouseholdUse { get; set; }
        /// <summary>The price households faced at the start: their use is measured against it.</summary>
        public double? ReferencePrice { get; set; }

        public double Total => BusinessUse + ChainUse + HouseholdUse;
    }

    /// <summary>
    /// How one city's businesses and households react to the prices they face, one period at a time. Constant
    /// elasticities around reference prices, with a lag and caps (settings: Economy, and each good's PriceSensitivity).
    /// Industries follow their margin: selling price minus the cost of their inputs, against the same at normal prices,
    /// so a dearer input cuts output down the chain. Output never exceeds capacity, nor what the city can sell when it
    /// has no way to export, nor the share of capacity the city's workers can staff (StaffedShare).
    /// SIMULATOR ONLY: in a real loaded city, CS2's own households and companies react, and the engine must never add a
    /// second reaction on top (the engine's demand stays fixed).
    /// </summary>
    public static class GoodsDynamics
    {
        /// <param name="buy">Applied price to buy each good (null = nothing reaches the city).</param>
        /// <param name="sell">Applied price the city sells each good at (null = it does not sell).</param>
        /// <param name="sellable">Most of a good the city can sell per day (its own use plus what the region buys), or
        /// null = no limit (it can export the rest).</param>
        public static void Step(CityModel city, ModelParameters settings, Func<string, double?> buy, Func<string, double?> sell,
                                Func<string, double?>? sellable = null)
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

            double ProducerPrice(string good) => settings.Goods.FirstOrDefault(g => g.Id == good)?.ProducerPrice ?? 0;
            // An input the city makes enough of costs what it sells it at; otherwise what it pays to buy it in.
            double InputPrice(string good) => city.Output(good) >= city.Use(good)
                ? sell(good) ?? ProducerPrice(good)
                : buy(good) ?? sell(good) ?? ProducerPrice(good);
            foreach (var ind in city.Industries.Values)
            {
                var capacity = ind.Capacity;
                if (capacity <= 0) { ind.Output = 0; continue; }
                var basePrice = ProducerPrice(ind.Good);
                var inputs = settings.Industries.FirstOrDefault(i => i.Id == ind.IndustryId)?.InputsPerUnit ?? new Dictionary<string, double>();
                // Like households, an industry reacts to changes from where it started, not to its starting position: it
                // makes what it reported, and a rise in what its inputs cost per unit acts like the same fall in its selling
                // price. (A plant that has always imported its inputs at a high price is not treated as failing on day one.)
                var inputCost = inputs.Sum(kv => kv.Value * InputPrice(kv.Key));
                ind.ReferenceInputCost ??= inputCost;
                var ratio = ((sell(ind.Good) ?? basePrice) - (inputCost - ind.ReferenceInputCost.Value)) / Math.Max(basePrice, 1e-9);
                var wanted = Math.Min(capacity, ind.BaseOutput * Math.Pow(Math.Max(ratio, 1e-9), r.SupplyElasticity));
                if (sellable?.Invoke(ind.Good) is double most) wanted = Math.Min(wanted, Math.Max(0, most));
                // A factory needs workers: understaffed, it makes at most its staffed share of capacity.
                wanted = Math.Min(wanted, capacity * StaffedShare(city, settings, ind));
                // An input no offer can bring in is limited to what the city makes of it itself.
                foreach (var kv in inputs.Where(kv => kv.Value > 0 && buy(kv.Key) == null))
                    wanted = Math.Min(wanted, city.Output(kv.Key) / kv.Value);
                var move = r.Adjustment * (wanted - ind.Output);
                var cap = r.MaxOutputStep * capacity;
                ind.Output = Math.Max(0, Math.Min(capacity, ind.Output + Math.Max(-cap, Math.Min(cap, move))));
            }
            UpdateChainUse(city, settings);
        }

        /// <summary>
        /// Share of an industry's capacity its city can staff: the lowest, over the groups it employs (JobsPerUnit above
        /// 0), of workers available (the group's people plus those commuting in, last period) over workers wanted (the
        /// group's local jobs plus every industry's jobs at full capacity), at most 1. 1 when people are not simulated.
        /// Uses only the city's state, so it is deterministic and never depends on today's output.
        /// </summary>
        public static double StaffedShare(CityModel city, ModelParameters settings, IndustryState industry)
        {
            if (city.People.Count == 0) return 1;
            var definition = settings.Industries.FirstOrDefault(i => i.Id == industry.IndustryId);
            if (definition == null) return 1;
            var share = 1.0;
            foreach (var kv in definition.JobsPerUnit.Where(kv => kv.Value > 0).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (!city.People.TryGetValue(kv.Key, out var g)) continue;   // a group the city does not simulate
                var wanted = g.LocalJobsPerPerson * g.Population
                    + city.Industries.Values.Sum(i => i.Capacity * PeopleDynamics.JobsPerUnit(settings, i.IndustryId, kv.Key));
                if (wanted > 0) share = Math.Min(share, (g.Population + g.CommutersIn) / wanted);
            }
            return Math.Max(0, share);
        }

        /// <summary>What the city's industries use up as inputs today, per good.</summary>
        public static void UpdateChainUse(CityModel city, ModelParameters settings)
        {
            foreach (var use in city.Uses.Values) use.ChainUse = 0;
            foreach (var ind in city.Industries.Values)
            {
                var inputs = settings.Industries.FirstOrDefault(i => i.Id == ind.IndustryId)?.InputsPerUnit;
                if (inputs == null) continue;
                foreach (var kv in inputs)
                {
                    if (!city.Uses.TryGetValue(kv.Key, out var use)) city.Uses[kv.Key] = use = new GoodUse { Good = kv.Key };
                    use.ChainUse += ind.Output * kv.Value;
                }
            }
        }
    }
}
