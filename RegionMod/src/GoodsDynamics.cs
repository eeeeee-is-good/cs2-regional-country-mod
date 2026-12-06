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
        /// <summary>Before step 9d: room for this industry's companies. Read only from older files, as the city's zoned land
        /// of the industry's zone (CityModel.ZonedLand) when that is not set; not used otherwise.</summary>
        public double Space { get; set; }
        /// <summary>Output when selling at the producer price (the supply curve's anchor).</summary>
        public double BaseOutput { get; set; }
        /// <summary>What its inputs cost per unit made at the start: output follows changes from it.</summary>
        public double? ReferenceInputCost { get; set; }
        public double Output { get; set; }
        /// <summary>What it would make this period with all the workers it needs (Step: everything but staffing caps it).
        /// Its jobs are counted at this, so jobs it cannot fill show as open jobs, which draw people in (as a building's
        /// free workplaces do in CS2). null = not yet worked out (Output is used).</summary>
        public double? WantedOutput { get; set; }

        public double Capacity => Companies * CapacityPerCompany;
    }

    /// <summary>What one city uses of one good per day: other businesses (fixed), the city's own industries that use it as
    /// an input (follows their output), and households (react to price).</summary>
    public sealed class GoodUse
    {
        public string Good { get; set; } = "";
        /// <summary>Use by businesses the model does not simulate. In a city with people it follows the population
        /// (GoodsDynamics.FollowPopulation); without people it is fixed. Changes made during play scale it.</summary>
        public double BusinessUse { get; set; }
        /// <summary>The population BusinessUse was last set for (GoodsDynamics.FollowPopulation): when the population
        /// changes, business use changes in proportion. null = not yet set, or the city has no people.</summary>
        public double? BusinessUsePopulation { get; set; }
        /// <summary>Use by the city's own industries as an input (settings: industries' inputsPerUnit).</summary>
        public double ChainUse { get; set; }
        /// <summary>Household use at the reference price, scaled by spending power.</summary>
        public double HouseholdBaseUse { get; set; }
        /// <summary>HouseholdBaseUse at the start.</summary>
        public double InitialHouseholdUse { get; set; }
        public double HouseholdUse { get; set; }
        /// <summary>Shops' services only (step 9d): the shops' work of selling the city's households their finished goods,
        /// by value (the good's RetailShare). Follows the households' use of those goods.</summary>
        public double RetailUse { get; set; }
        /// <summary>The price households faced at the start: their use is measured against it.</summary>
        public double? ReferencePrice { get; set; }
        /// <summary>Step 9e, the visit good only (VisitRule.Good): what visitors from the region's other cities and tourists
        /// from abroad buy here this period (PeopleDynamics.Visits).</summary>
        public double VisitorSpending { get; set; }
        /// <summary>Step 9e, the visit good only: what the city's residents spend in other cities this period instead of
        /// here. Never more than its households' use (Visits scales the trips down to it).</summary>
        public double SpendingAway { get; set; }

        /// <summary>All use: businesses, the city's own industries, households (less what residents spend away, never below
        /// 0) and visitors.</summary>
        public double Total => BusinessUse + ChainUse + Math.Max(0, HouseholdUse + RetailUse - SpendingAway) + VisitorSpending;
    }

    /// <summary>One input of an industry: how much of it goes into one unit made, at what price.</summary>
    public sealed class InputCost
    {
        public string Good { get; set; } = "";
        public double PerUnit { get; set; }
        public double Price { get; set; }
        public double Cost => PerUnit * Price;
    }

    /// <summary>
    /// How one city's businesses and households react to the prices they face, one period at a time. Constant
    /// elasticities around reference prices, with a lag and caps (settings: Economy, and each good's PriceSensitivity).
    /// Industries follow their margin: selling price minus the cost of their inputs, against the same at normal prices,
    /// so a dearer input cuts output down the chain. Output never exceeds capacity, nor what the city can sell when it
    /// has no way to export, nor the share of capacity the city's workers can staff (StaffedShare). Shops (commercial
    /// industries, step 9d) sell what the city's residents spend with them: their output follows the city's use of their
    /// good (services, and the retail of the finished goods households buy), not a margin.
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
                // Households face the city's own selling price for what it makes, and the import price for the rest.
                var faced = MixedPrice(city.Output(use.Good), use.Total, sell(use.Good) ?? buy(use.Good) ?? basePrice,
                                       buy(use.Good) ?? sell(use.Good) ?? basePrice);
                use.ReferencePrice ??= faced;
                // A good that was free and still is (a producer price of 0) keeps its use: the ratio is 1, not 0 / tiny.
                var ratio = use.ReferencePrice.Value > 0 || faced > 0 ? faced / Math.Max(use.ReferencePrice.Value, 1e-9) : 1;
                var wanted = use.HouseholdBaseUse * Math.Pow(Math.Max(ratio, 1e-9), -(good?.PriceSensitivity ?? 0));
                use.HouseholdUse += r.Adjustment * (wanted - use.HouseholdUse);
            }
            UpdateRetailUse(city, settings);

            double ProducerPrice(string good) => settings.Goods.FirstOrDefault(g => g.Id == good)?.ProducerPrice ?? 0;
            foreach (var ind in city.Industries.Values)
            {
                var capacity = ind.Capacity;
                if (capacity <= 0) { ind.Output = 0; ind.WantedOutput = 0; continue; }
                var basePrice = ProducerPrice(ind.Good);
                var inputs = settings.Industries.FirstOrDefault(i => i.Id == ind.IndustryId)?.InputsPerUnit ?? new Dictionary<string, double>();
                double wanted;
                if (CityModel.ZoneOf(settings, ind.IndustryId) == ZoneType.Commercial)
                {
                    // Shops (step 9d) sell what the city's residents spend with them: their output follows its use of the
                    // shops' good (services and the retail of finished goods), not a margin.
                    wanted = Math.Min(capacity, city.Use(ind.Good));
                }
                else
                {
                    // Like households, an industry reacts to changes from where it started, not to its starting position: it
                    // makes what it reported, and a rise in what its inputs cost per unit acts like the same fall in its selling
                    // price. (A plant that has always imported its inputs at a high price is not treated as failing on day one.)
                    var inputCost = InputCosts(city, settings, ind.IndustryId, buy, sell).Sum(c => c.Cost);
                    ind.ReferenceInputCost ??= inputCost;
                    var margin = (sell(ind.Good) ?? basePrice) - (inputCost - ind.ReferenceInputCost.Value);
                    // A good with a producer price of 0: it makes what it reported while its margin holds (not 0 / tiny).
                    var ratio = basePrice > 0 ? margin / basePrice : margin >= 0 ? 1 : 0;
                    wanted = Math.Min(capacity, ind.BaseOutput * Math.Pow(Math.Max(ratio, 1e-9), r.SupplyElasticity));
                    if (sellable?.Invoke(ind.Good) is double most) wanted = Math.Min(wanted, Math.Max(0, most));
                }
                // An input no offer can bring in is limited to what the city makes of it itself.
                foreach (var kv in inputs.Where(kv => kv.Value > 0 && buy(kv.Key) == null))
                    wanted = Math.Min(wanted, city.Output(kv.Key) / kv.Value);
                ind.WantedOutput = Math.Max(0, wanted);
                // A factory needs workers: understaffed, it makes at most its staffed share of capacity.
                wanted = Math.Min(wanted, capacity * StaffedShare(city, settings, ind));
                var move = r.Adjustment * (wanted - ind.Output);
                var cap = r.MaxOutputStep * capacity;
                ind.Output = Math.Max(0, Math.Min(capacity, ind.Output + Math.Max(-cap, Math.Min(cap, move))));
            }
            UpdateChainUse(city, settings);
        }

        /// <summary>
        /// What an industry's inputs cost per unit it makes, input by input (settings: the industry's InputsPerUnit), in
        /// good id order. What the city makes of an input itself costs what the city sells it at, the rest what it pays to
        /// buy it in (MixedPrice; the producer price when neither is known). Their sum is what the margin is measured with.
        /// </summary>
        public static List<InputCost> InputCosts(CityModel city, ModelParameters settings, string industryId,
                                                 Func<string, double?> buy, Func<string, double?> sell)
        {
            var inputs = settings.Industries.FirstOrDefault(i => i.Id == industryId)?.InputsPerUnit ?? new Dictionary<string, double>();
            return inputs.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
            {
                var producer = settings.Goods.FirstOrDefault(g => g.Id == kv.Key)?.ProducerPrice ?? 0;
                var price = MixedPrice(city.Output(kv.Key), city.Use(kv.Key), sell(kv.Key) ?? producer, buy(kv.Key) ?? sell(kv.Key) ?? producer);
                return new InputCost { Good = kv.Key, PerUnit = kv.Value, Price = price };
            }).ToList();
        }

        /// <summary>
        /// The price a city's users of a good pay on average: the share it makes itself at its own price, the rest at what
        /// buying it in costs. Continuous (step 9c): it used to switch from one to the other as output crossed use, and a
        /// factory using all of an input its city makes (a steel mill and its ore mine, at balance) then saw its input cost
        /// jump each time its own output went a little over, and its output cycled.
        /// </summary>
        public static double MixedPrice(double output, double use, double own, double bought)
        {
            if (use <= 0 || output >= use) return own;
            var share = Math.Max(0, output) / use;
            return share * own + (1 - share) * bought;
        }

        /// <summary>
        /// Share of an industry's capacity its city can staff: the lowest, over the groups it employs (JobsPerUnit above
        /// 0), of workers available (the group's people plus those commuting in, last period) over workers wanted (the
        /// group's other local jobs and city services plus every industry's jobs at full capacity, offices included, and
        /// the shops' jobs at what they sell), at most 1. 1 when people are not simulated.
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
                // Shops staff what they sell (their output follows sales), the others their whole capacity.
                var wanted = g.LocalJobsPerPerson * g.Population + PeopleDynamics.ServiceJobs(city, settings, kv.Key)
                    + city.Industries.Values.Sum(i => (CityModel.ZoneOf(settings, i.IndustryId) == ZoneType.Commercial ? i.Output : i.Capacity)
                                                      * PeopleDynamics.JobsPerUnit(settings, i.IndustryId, kv.Key));
                if (wanted > 0) share = Math.Min(share, (g.Population + g.CommutersIn) / wanted);
            }
            return Math.Max(0, share);
        }

        /// <summary>
        /// For a city just given people: an industry that cannot be staffed reported what its workers make, but would make
        /// more with more workers, up to its capacity. Its supply anchor (BaseOutput, what it makes at the producer price)
        /// is raised to what it would make fully staffed, so its output rises as workers arrive. Shops follow sales instead.
        /// </summary>
        public static void AnchorToStaff(CityModel city, ModelParameters settings)
        {
            foreach (var ind in city.Industries.Values)
            {
                if (CityModel.ZoneOf(settings, ind.IndustryId) == ZoneType.Commercial || ind.Capacity <= 0) continue;
                var share = StaffedShare(city, settings, ind);
                if (share > 0 && share < 1) ind.BaseOutput = Math.Min(ind.Capacity, Math.Max(ind.BaseOutput, ind.BaseOutput / share));
            }
        }

        /// <summary>
        /// Who uses a good in a city that is being set up, by the good's stage (step 9c). Of the use the city reported, its
        /// own factories' inputs (chain use) come first.
        ///   - Stage not set: the rest is split between businesses and households (economy.businessShareOfUse), as before.
        ///   - Raw good or part: no household use; the rest is other business use (for example construction).
        ///   - Finished good, in a city with people: households use population x householdUsePerPerson (their use then
        ///     follows spending per person and price); the rest of the reported use, if any, is other business use. A
        ///     reported figure below chain plus household use is raised to it: people buy finished goods whatever was
        ///     reported. Without people, the reported use is split as for a good with no stage.
        /// Only goods the city reports take part (as everywhere: an unreported good is unknown, never zero). Run when a
        /// city is built from its figures and when it is given people; it only moves use between business and households
        /// before anything has reacted, so running it twice changes nothing.
        /// </summary>
        public static void SetUpHouseholdUse(CityModel city, ModelParameters settings)
        {
            var population = city.TotalPopulation();
            // Finished goods first: the shops' services (second pass) include the retail of them.
            for (var pass = 0; pass < 2; pass++)
            {
                if (pass == 1) UpdateRetailUse(city, settings);
                foreach (var use in city.Uses.Values)
                {
                    var good = settings.Goods.FirstOrDefault(g => g.Id == use.Good);
                    if (good?.Stage == null || (good.Stage == GoodStage.Service) != (pass == 1)) continue;
                    var rest = use.BusinessUse + use.HouseholdBaseUse + use.RetailUse;
                    double households;
                    if (good.Stage == GoodStage.Raw || good.Stage == GoodStage.Part) households = 0;
                    else if (city.People.Count > 0) households = population * good.HouseholdUsePerPerson;
                    else continue;
                    use.BusinessUse = Math.Max(0, rest - households - use.RetailUse);
                    use.HouseholdBaseUse = use.InitialHouseholdUse = use.HouseholdUse = households;
                }
            }
        }

        /// <summary>
        /// The shops' work of selling finished goods (step 9d), for each good with a RetailShare: the value of the city's
        /// households' use of finished goods at their producer prices x RetailShare, in units of that good (at its
        /// producer price). Only the work counts: the goods themselves are the households' use of them, not counted again.
        /// </summary>
        public static void UpdateRetailUse(CityModel city, ModelParameters settings)
        {
            foreach (var use in city.Uses.Values)
            {
                var good = settings.Goods.FirstOrDefault(g => g.Id == use.Good);
                if (good == null || !(good.RetailShare > 0) || !(good.ProducerPrice > 0)) { use.RetailUse = 0; continue; }
                var value = city.Uses.Values.Sum(u =>
                {
                    var f = settings.Goods.FirstOrDefault(g => g.Id == u.Good);
                    return f?.Stage == GoodStage.Finished ? u.HouseholdUse * f.ProducerPrice : 0;
                });
                use.RetailUse = value * good.RetailShare / good.ProducerPrice;
            }
        }

        /// <summary>
        /// Ties other businesses' use of each good to the population: the first time (a city just given people, or one from
        /// a file saved before this rule) it records the population; after that business use changes in proportion to it
        /// (so a change made during play, a boom or a recession, stays as a share per person).
        /// Households already follow it (their use follows spending, which follows the people and their jobs), and the
        /// city's factories' inputs follow their output, which their workers cap (StaffedShare). Nothing without people.
        /// </summary>
        public static void FollowPopulation(CityModel city)
        {
            if (city.People.Count == 0) return;
            var population = city.TotalPopulation();
            foreach (var use in city.Uses.Values)
            {
                if (use.BusinessUsePopulation is double before && before > 0) use.BusinessUse *= population / before;
                use.BusinessUsePopulation = population > 0 ? population : (double?)null;
            }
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
