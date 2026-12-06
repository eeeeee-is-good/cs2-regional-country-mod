using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;

namespace Regions.Mod
{
    /// <summary>How far a city's real state is behind the mod's estimate of it: estimate minus real, per industry
    /// (companies) and per people group (people). Positive = it should have more; negative = fewer.</summary>
    public sealed class CatchUpGap
    {
        public SortedDictionary<string, double> Companies { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public SortedDictionary<string, double> People { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);

        public bool IsEmpty() => Companies.Values.All(v => Math.Abs(v) < 0.5) && People.Values.All(v => Math.Abs(v) < 0.5);
    }

    /// <summary>What happens when a city loads: what it catches up on now (within the caps), and what is left for later loads.</summary>
    public sealed class CatchUpPlan
    {
        public string CityId { get; set; } = "";
        /// <summary>Whole companies that leave, by industry id. Their buildings stay standing, empty.</summary>
        public SortedDictionary<string, int> CompaniesLeave { get; set; } = new SortedDictionary<string, int>(StringComparer.Ordinal);
        /// <summary>People who move out, by group. Their homes stay standing, empty.</summary>
        public SortedDictionary<string, double> HouseholdsLeave { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Companies an industry should grow to, by industry id: its demand is raised for a while.</summary>
        public SortedDictionary<string, double> DemandTargets { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>People the city is owed, by group: they may move in on top of the region's usual allowance.</summary>
        public SortedDictionary<string, double> NewcomersOwed { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>What is left to catch up on later loads.</summary>
        public CatchUpGap Remaining { get; set; } = new CatchUpGap();

        public bool IsEmpty() => CompaniesLeave.Count == 0 && HouseholdsLeave.Count == 0 && DemandTargets.Count == 0 && NewcomersOwed.Count == 0;

        /// <summary>The plan in words, for the panel and the log.</summary>
        public List<string> Describe(ModelParameters settings)
        {
            string Industry(string id) => settings.Industries.FirstOrDefault(i => i.Id == id)?.Name ?? id;
            string Group(string id) => settings.PeopleGroups.FirstOrDefault(g => g.Id == id)?.Name ?? id;
            var lines = new List<string>();
            foreach (var kv in CompaniesLeave) lines.Add($"{kv.Value} {(kv.Value == 1 ? "company leaves" : "companies leave")} {Industry(kv.Key)} (buildings stay empty)");
            foreach (var kv in HouseholdsLeave) lines.Add($"{Math.Round(kv.Value)} {Group(kv.Key)} people move out (homes stay empty)");
            foreach (var kv in DemandTargets) lines.Add($"demand raised for {Industry(kv.Key)}, to grow to about {Math.Round(kv.Value)} companies");
            foreach (var kv in NewcomersOwed) lines.Add($"up to {Math.Round(kv.Value)} more {Group(kv.Key)} people may move in");
            if (!Remaining.IsEmpty()) lines.Add("the rest is caught up on later loads");
            return lines;
        }
    }

    /// <summary>A catch-up being carried out over the first days after loading.</summary>
    public sealed class CatchUpProgress
    {
        public string CityId { get; set; } = "";
        public int DaysLeft { get; set; }
        public SortedDictionary<string, int> CompaniesLeft { get; set; } = new SortedDictionary<string, int>(StringComparer.Ordinal);
        public SortedDictionary<string, double> HouseholdsLeft { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Plans a city's catch-up on load (settings: catchUp, effects.catchUp). The gap is the mod's estimate of the city
    /// minus what the game reports, plus whatever was left over from earlier loads. Each load closes it as far as the caps
    /// allow: at most MaxCompanyShare of an industry's companies leave (at least one, when any should), at most
    /// MaxHouseholdShare of a group moves out; growth is never forced: demand is raised and the game grows by itself.
    /// </summary>
    public static class CatchUp
    {
        public static CatchUpGap Gap(CityModel estimate, CitySnapshot figures, ModelParameters settings, CatchUpGap? outstanding)
        {
            var gap = new CatchUpGap();
            foreach (var ind in estimate.Industries.Values)
            {
                var obs = figures.Resources.FirstOrDefault(r => r.ResourceId == ind.Good);
                if (obs?.ProducerCompanyCount is not int real) continue;   // unknown: nothing to compare
                gap.Companies[ind.IndustryId] = ind.Companies - real;
            }
            foreach (var g in estimate.People.Values)
            {
                var obs = figures.People.FirstOrDefault(p => p.GroupId == g.GroupId);
                if (obs?.Population is not double real) continue;
                gap.People[g.GroupId] = g.Population - real;
            }
            if (outstanding != null)
            {
                foreach (var kv in outstanding.Companies) gap.Companies[kv.Key] = (gap.Companies.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
                foreach (var kv in outstanding.People) gap.People[kv.Key] = (gap.People.TryGetValue(kv.Key, out var v) ? v : 0) + kv.Value;
            }
            return gap;
        }

        public static CatchUpPlan Plan(string cityId, CatchUpGap gap, CitySnapshot figures, ModelParameters settings)
        {
            var rule = settings.CatchUp;
            var plan = new CatchUpPlan { CityId = cityId };
            foreach (var kv in gap.Companies)
            {
                var good = settings.Industries.FirstOrDefault(i => i.Id == kv.Key)?.Good;
                var real = figures.Resources.FirstOrDefault(r => r.ResourceId == good)?.ProducerCompanyCount ?? 0;
                var most = Math.Max(1, (int)Math.Floor(rule.MaxCompanyShare * real));
                if (kv.Value <= -1)
                {
                    var leave = Math.Min(Math.Min((int)Math.Floor(-kv.Value), most), real);
                    if (leave > 0) plan.CompaniesLeave[kv.Key] = leave;
                    Carry(plan.Remaining.Companies, kv.Key, kv.Value + leave);
                }
                else if (kv.Value >= 1)
                {
                    var grow = Math.Min(kv.Value, most);
                    plan.DemandTargets[kv.Key] = real + grow;
                    Carry(plan.Remaining.Companies, kv.Key, kv.Value - grow);
                }
                else Carry(plan.Remaining.Companies, kv.Key, kv.Value);
            }
            foreach (var kv in gap.People)
            {
                var real = figures.People.FirstOrDefault(p => p.GroupId == kv.Key)?.Population ?? 0;
                var most = rule.MaxHouseholdShare * real;
                var n = Math.Min(Math.Abs(kv.Value), most);
                if (kv.Value <= -0.5 && n > 0) plan.HouseholdsLeave[kv.Key] = n;
                else if (kv.Value >= 0.5 && n > 0) plan.NewcomersOwed[kv.Key] = n;
                else n = 0;
                // Step 9f: people are carried to the next load however few (under half a person is not caught up, but
                // dropping it would lose them from the region's count); companies under half a company are dropped.
                Carry(plan.Remaining.People, kv.Key, kv.Value - Math.Sign(kv.Value) * n, least: 1e-9);
            }
            return plan;
        }

        private static void Carry(SortedDictionary<string, double> into, string key, double value, double least = 0.5)
        {
            if (Math.Abs(value) >= least) into[key] = value;
        }
    }
}
