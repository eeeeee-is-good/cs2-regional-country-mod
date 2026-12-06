using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Engine;

namespace Regions.Mod
{
    /// <summary>
    /// The region's clock (how many in-game days have been played, which city is loaded) and the mod's day-to-day
    /// bookkeeping of people: the loaded city's population yesterday, the migrants the closed cities offered it, the
    /// commuter traffic on each link, and how many people the region has gained from and lost to abroad.
    /// </summary>
    public sealed class RegionClock
    {
        public int Day { get; set; }
        /// <summary>The city being played, or null when none is loaded.</summary>
        public string? Loaded { get; set; }
        /// <summary>The day the loaded city was loaded.</summary>
        public int LoadedSince { get; set; }
        /// <summary>The loaded city's population yesterday, by group (to see who arrived and who left).</summary>
        public SortedDictionary<string, double> LoadedPopulation { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Migrants offered to the loaded city yesterday, by "cityId/group".</summary>
        public SortedDictionary<string, double> MigrantOffers { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Commuter traffic yesterday, in goods-per-day equivalents by link id.</summary>
        public SortedDictionary<string, double> CommuterLoads { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Visitors yesterday (step 9e: day trips and overnight stays, the loaded city's credited ones included), by
        /// link id. Each takes VisitRule.TripLoad of the link's room. ESTIMATES; nobody moves.</summary>
        public SortedDictionary<string, double> VisitorTrips { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>People who came into the region from abroad, and who left it, since day 0.</summary>
        public double PeopleFromAbroad { get; set; }
        public double PeopleToAbroad { get; set; }
        /// <summary>What each city still has to catch up on at its next load, by city id.</summary>
        public SortedDictionary<string, CatchUpGap> Outstanding { get; set; } = new SortedDictionary<string, CatchUpGap>(StringComparer.Ordinal);
        /// <summary>The loaded city's catch-up being carried out, if any.</summary>
        public CatchUpProgress? Progress { get; set; }
        /// <summary>Newcomers the loaded city is owed by its catch-up, by group: they were already counted in the region
        /// while it was closed, so their arrival is not taken from other cities again.</summary>
        public SortedDictionary<string, double> OwedIn { get; set; } = new SortedDictionary<string, double>(StringComparer.Ordinal);

        public RegionClock Copy() => new RegionClock
        {
            Day = Day, Loaded = Loaded, LoadedSince = LoadedSince, PeopleFromAbroad = PeopleFromAbroad, PeopleToAbroad = PeopleToAbroad,
            LoadedPopulation = new SortedDictionary<string, double>(LoadedPopulation, StringComparer.Ordinal),
            MigrantOffers = new SortedDictionary<string, double>(MigrantOffers, StringComparer.Ordinal),
            CommuterLoads = new SortedDictionary<string, double>(CommuterLoads, StringComparer.Ordinal),
            VisitorTrips = new SortedDictionary<string, double>(VisitorTrips, StringComparer.Ordinal),
            Outstanding = new SortedDictionary<string, CatchUpGap>(Outstanding.ToDictionary(kv => kv.Key, kv => new CatchUpGap
            {
                Companies = new SortedDictionary<string, double>(kv.Value.Companies, StringComparer.Ordinal),
                People = new SortedDictionary<string, double>(kv.Value.People, StringComparer.Ordinal),
            }), StringComparer.Ordinal),
            Progress = Progress == null ? null : new CatchUpProgress
            {
                CityId = Progress.CityId, DaysLeft = Progress.DaysLeft,
                CompaniesLeft = new SortedDictionary<string, int>(Progress.CompaniesLeft, StringComparer.Ordinal),
                HouseholdsLeft = new SortedDictionary<string, double>(Progress.HouseholdsLeft, StringComparer.Ordinal),
            },
            OwedIn = new SortedDictionary<string, double>(OwedIn, StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// What the mod keeps in its region folder, outside any save. RegionStore's RegionFolder keeps it on disk;
    /// MemoryRegionStorage keeps it in memory (sandbox and tests). Same data either way.
    /// </summary>
    public interface IRegionStorage
    {
        RegionManifest ReadRegion();
        void WriteRegion(RegionManifest manifest);
        /// <summary>Each city's latest published figures (written when the city is saved).</summary>
        IReadOnlyList<CitySnapshot> ReadCities();
        /// <summary>Accepts only a newer seq than the one stored, so an older save never overwrites newer figures.</summary>
        void WriteCity(CitySnapshot snapshot);
        SignalState? ReadSignals();
        void WriteSignals(SignalState signals);
        RegionClock ReadClock();
        void WriteClock(RegionClock clock);
        /// <summary>The mod's own estimate of a city as it is now (the closed cities move on with the region).</summary>
        CityModel? ReadEstimate(string cityId);
        void WriteEstimate(CityModel city);
        /// <summary>Step 9f: forgets a city removed from the region: its published figures and the mod's estimate of it.
        /// Nothing else (the region file is written separately).</summary>
        void DeleteCity(string cityId);
    }

    public sealed class MemoryRegionStorage : IRegionStorage
    {
        public RegionManifest Region { get; set; } = new RegionManifest();
        public SortedDictionary<string, CitySnapshot> Cities { get; set; } = new SortedDictionary<string, CitySnapshot>(StringComparer.Ordinal);
        public SignalState? Signals { get; set; }
        public RegionClock Clock { get; set; } = new RegionClock();
        public SortedDictionary<string, CityModel> Estimates { get; set; } = new SortedDictionary<string, CityModel>(StringComparer.Ordinal);

        public RegionManifest ReadRegion() => Region;
        public void WriteRegion(RegionManifest manifest) => Region = manifest;
        public IReadOnlyList<CitySnapshot> ReadCities() => Cities.Values.ToList();
        public void WriteCity(CitySnapshot snapshot)
        {
            if (Region.Cities.All(c => c.CityId != snapshot.CityId)) throw new ArgumentException($"city '{snapshot.CityId}' is not in the region");
            if (Cities.TryGetValue(snapshot.CityId, out var current) && snapshot.Seq <= current.Seq)
                throw new ArgumentException($"city '{snapshot.CityId}': seq {snapshot.Seq} is not newer than the saved {current.Seq}");
            Cities[snapshot.CityId] = snapshot;
        }
        public SignalState? ReadSignals() => Signals;
        public void WriteSignals(SignalState signals) => Signals = signals;
        public RegionClock ReadClock() => Clock;
        public void WriteClock(RegionClock clock) => Clock = clock;
        public CityModel? ReadEstimate(string cityId) => Estimates.TryGetValue(cityId, out var c) ? c : null;
        public void WriteEstimate(CityModel city) => Estimates[city.CityId] = city;
        public void DeleteCity(string cityId) { Cities.Remove(cityId); Estimates.Remove(cityId); }
    }
}
