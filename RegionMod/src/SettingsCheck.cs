using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
{
    /// <summary>
    /// Checks the settings the simulator uses (the engine checks the ones it uses itself: goods, transport costs,
    /// tariffs, scarcity, price step). Every problem is reported in words; nothing is clamped silently.
    /// </summary>
    public static class SettingsCheck
    {
        public static List<string> Problems(ModelParameters s)
        {
            var p = new List<string>();
            if (s == null) return new List<string> { "settings are missing" };
            // Step 9f: every block the model reads must be there (a region file can say null); each one is named.
            foreach (var (name, block) in new (string, object?)[]
                     {
                         ("goods", s.Goods), ("industries", s.Industries), ("peopleGroups", s.PeopleGroups), ("modeCosts", s.ModeCosts),
                         ("importTariffs", s.ImportTariffs), ("prices", s.Prices), ("economy", s.Economy), ("people", s.People),
                         ("effects", s.Effects), ("catchUp", s.CatchUp), ("game", s.Game),
                     })
                if (block == null) p.Add($"{name} is missing (null); remove the line to get the defaults");
            foreach (var (name, list) in new (string, IEnumerable<object?>?)[]
                     {
                         ("goods", s.Goods), ("industries", s.Industries), ("peopleGroups", s.PeopleGroups), ("modeCosts", s.ModeCosts),
                         ("importTariffs", s.ImportTariffs),
                     })
                if (list != null && list.Any(x => x == null)) p.Add($"{name}: an entry is empty (null)");
            if (p.Count > 0) return p;

            void NonNegative(string name, double v) { if (!(v >= 0) || double.IsInfinity(v)) p.Add($"{name} must be a number >= 0, got {v}"); }
            void Share(string name, double v) { if (!(v >= 0 && v <= 1)) p.Add($"{name} must be between 0 and 1, got {v}"); }
            void Days(string name, int v) { if (v < 0) p.Add($"{name} must be a whole number of days >= 0, got {v}"); }

            var goods = new HashSet<string>(s.Goods.Select(g => g.Id), StringComparer.Ordinal);
            foreach (var g in s.Goods)
            {
                // Above 10, a 1% fall in price would raise households' use by more than 10%, and a large fall makes it
                // explode (use x price ratio ^ -sensitivity). 0 = not at all (food), 1 = a lot (luxuries).
                if (!(g.PriceSensitivity >= 0 && g.PriceSensitivity <= MaxPriceSensitivity))
                    p.Add($"goods[{g.Id}].priceSensitivity must be between 0 and {MaxPriceSensitivity}, got {g.PriceSensitivity}");
                NonNegative($"goods[{g.Id}].householdUsePerPerson", g.HouseholdUsePerPerson);
                NonNegative($"goods[{g.Id}].businessUsePerPerson", g.BusinessUsePerPerson);
                if (g.ExportPrice is double export) NonNegative($"goods[{g.Id}].exportPrice", export);
                if (g.HouseholdUsePerPerson > 0 && g.Stage != GoodStage.Finished && g.Stage != GoodStage.Service)
                    p.Add($"goods[{g.Id}].householdUsePerPerson: people buy finished goods and services only; set its stage to Finished or Service, or the use to 0");
                NonNegative($"goods[{g.Id}].retailShare", g.RetailShare);
                if (g.RetailShare > 0 && g.Stage != GoodStage.Service)
                    p.Add($"goods[{g.Id}].retailShare: only a service sold in shops counts the retail of goods; set its stage to Service or the share to 0");
                if (g.Local && g.Weightless)
                    p.Add($"goods[{g.Id}]: a good cannot be both local (never traded) and weightless (traded with no freight)");
            }

            var groups = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in s.PeopleGroups)
            {
                if (string.IsNullOrEmpty(g.Id) || !groups.Add(g.Id)) p.Add($"peopleGroups[{g.Id}]: empty or duplicate id");
                NonNegative($"peopleGroups[{g.Id}].defaultPopulation", g.DefaultPopulation);
            }

            var industries = new HashSet<string>(StringComparer.Ordinal);
            foreach (var i in s.Industries)
            {
                if (string.IsNullOrEmpty(i.Id) || !industries.Add(i.Id)) p.Add($"industries[{i.Id}]: empty or duplicate id");
                if (!goods.Contains(i.Good)) p.Add($"industries[{i.Id}]: makes '{i.Good}', which is not in the goods list");
                NonNegative($"industries[{i.Id}].capacityPerCompany", i.CapacityPerCompany);
                if (i.JobsPerUnit == null) p.Add($"industries[{i.Id}].jobsPerUnit is missing (null); use {{}} for none");
                if (i.InputsPerUnit == null) p.Add($"industries[{i.Id}].inputsPerUnit is missing (null); use {{}} for none");
                foreach (var kv in i.JobsPerUnit ?? new Dictionary<string, double>())
                {
                    if (!groups.Contains(kv.Key)) p.Add($"industries[{i.Id}].jobsPerUnit: '{kv.Key}' is not a people group");
                    NonNegative($"industries[{i.Id}].jobsPerUnit[{kv.Key}]", kv.Value);
                }
                foreach (var kv in i.InputsPerUnit ?? new Dictionary<string, double>())
                {
                    if (!goods.Contains(kv.Key)) p.Add($"industries[{i.Id}].inputsPerUnit: '{kv.Key}' is not in the goods list");
                    NonNegative($"industries[{i.Id}].inputsPerUnit[{kv.Key}]", kv.Value);
                }
            }

            var e = s.Economy;
            NonNegative("economy.supplyElasticity", e.SupplyElasticity);
            Share("economy.adjustment", e.Adjustment);
            Share("economy.maxOutputStep", e.MaxOutputStep);
            Share("economy.businessShareOfUse", e.BusinessShareOfUse);
            NonNegative("economy.entryPremium", e.EntryPremium);
            Share("economy.entryUtilisation", e.EntryUtilisation);
            Share("economy.companyGrowth", e.CompanyGrowth);
            NonNegative("economy.minCompanyGrowth", e.MinCompanyGrowth);
            Share("economy.exitUtilisation", e.ExitUtilisation);
            Share("economy.companyShrink", e.CompanyShrink);
            NonNegative("economy.initialSpaceRatio", e.InitialSpaceRatio);
            NonNegative("economy.initialExtractionLandRatio", e.InitialExtractionLandRatio);
            NonNegative("economy.salesHeadroom", e.SalesHeadroom);
            if (!(e.InitialShopUtilisation > 0 && e.InitialShopUtilisation <= 1))
                p.Add($"economy.initialShopUtilisation must be above 0 and at most 1, got {e.InitialShopUtilisation}");

            var r = s.People;
            Share("people.initialEmploymentRate", r.InitialEmploymentRate);
            Share("people.minLocalJobShare", r.MinLocalJobShare);
            Share("people.serviceJobsPerHome", r.ServiceJobsPerHome);
            NonNegative("people.initialHousingRatio", r.InitialHousingRatio);
            NonNegative("people.zonedHousingRatio", r.ZonedHousingRatio);
            Share("people.housingGrowth", r.HousingGrowth);
            Share("people.freeHousingTarget", r.FreeHousingTarget);
            Share("people.housingDemandUnemployment", r.HousingDemandUnemployment);
            Share("people.maxDepartureShare", r.MaxDepartureShare);
            NonNegative("people.commuteMaxKm", r.CommuteMaxKm);
            Share("people.migrationRate", r.MigrationRate);
            Share("people.maxMigrationShare", r.MaxMigrationShare);
            Share("people.migrationMinGap", r.MigrationMinGap);
            Share("people.immigrationRate", r.ImmigrationRate);
            Share("people.emigrationThreshold", r.EmigrationThreshold);
            Share("people.emigrationRate", r.EmigrationRate);
            NonNegative("people.unemployedSpending", r.UnemployedSpending);
            NonNegative("people.commuterLoad", r.CommuterLoad);
            NonNegative("effects.maxPriceChange", s.Effects.MaxPriceChange);
            Share("catchUp.maxCompanyShare", s.CatchUp.MaxCompanyShare);
            Share("catchUp.maxHouseholdShare", s.CatchUp.MaxHouseholdShare);
            Days("catchUp.spreadDays", s.CatchUp.SpreadDays);
            Days("catchUp.demandBoostDays", s.CatchUp.DemandBoostDays);
            Share("game.immigrationRate", s.Game.ImmigrationRate);
            Share("game.emigrationThreshold", s.Game.EmigrationThreshold);
            Share("game.emigrationRate", s.Game.EmigrationRate);
            if (s.Visits is VisitRule v)
            {
                // The default visit good missing is a region from before steps 9d/9e (no shops' services): no visiting, as
                // VisitRule says. Any other name that is not a good is a typo, and reported.
                if (!string.IsNullOrEmpty(v.Good) && !goods.Contains(v.Good) && v.Good != RegionDefaults.Services)
                    p.Add($"visits.good: '{v.Good}' is not in the goods list (leave it empty for no visiting)");
                Share("visits.dayTripShare", v.DayTripShare);
                Share("visits.overnightShare", v.OvernightShare);
                if (v.DayTripShare + v.OvernightShare > 1) p.Add($"visits: dayTripShare + overnightShare must be at most 1, got {v.DayTripShare + v.OvernightShare}");
                NonNegative("visits.tripMaxKm", v.TripMaxKm);
                if (!(v.DistanceDecayKm > 0) || double.IsInfinity(v.DistanceDecayKm)) p.Add($"visits.distanceDecayKm must be a number > 0, got {v.DistanceDecayKm}");
                NonNegative("visits.dayTripSpending", v.DayTripSpending);
                NonNegative("visits.overnightSpending", v.OvernightSpending);
                NonNegative("visits.touristRate", v.TouristRate);
                NonNegative("visits.touristSpending", v.TouristSpending);
                NonNegative("visits.tripLoad", v.TripLoad);
                NonNegative("visits.homeWeight", v.HomeWeight);
            }
            if (!(s.Game.ImportVolumeThreshold > 0 && !double.IsInfinity(s.Game.ImportVolumeThreshold)))
                p.Add($"game.importVolumeThreshold must be a number > 0, got {s.Game.ImportVolumeThreshold}");
            return p;
        }

        /// <summary>The largest goods' priceSensitivity accepted (see Problems).</summary>
        public const double MaxPriceSensitivity = 10;
    }
}
