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
            if (s.Industries == null || s.PeopleGroups == null || s.Economy == null || s.People == null || s.Goods == null)
            {
                p.Add("settings: a required list or block is missing");
                return p;
            }

            void NonNegative(string name, double v) { if (!(v >= 0) || double.IsInfinity(v)) p.Add($"{name} must be a number >= 0, got {v}"); }
            void Share(string name, double v) { if (!(v >= 0 && v <= 1)) p.Add($"{name} must be between 0 and 1, got {v}"); }

            var goods = new HashSet<string>(s.Goods.Select(g => g.Id), StringComparer.Ordinal);
            foreach (var g in s.Goods)
            {
                NonNegative($"goods[{g.Id}].priceSensitivity", g.PriceSensitivity);
                NonNegative($"goods[{g.Id}].householdUsePerPerson", g.HouseholdUsePerPerson);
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
            if (s.Visits is VisitRule v)
            {
                if (!string.IsNullOrEmpty(v.Good) && !goods.Contains(v.Good))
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
            }
            if (s.Game != null && !(s.Game.ImportVolumeThreshold > 0 && !double.IsInfinity(s.Game.ImportVolumeThreshold)))
                p.Add($"game.importVolumeThreshold must be a number > 0, got {s.Game.ImportVolumeThreshold}");
            return p;
        }
    }
}
