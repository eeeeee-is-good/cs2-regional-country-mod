using System;
using System.Collections.Generic;
using System.Linq;
using Regions.Contracts;
using Regions.Mod;

namespace Regions.Simulator
{
    /// <summary>
    /// SIMULATOR ONLY. Plays the loaded city the way unmodded CS2 would, as grouped numbers:
    ///   - imports cost the world price, exports fetch the producer price (no region, no freight);
    ///   - people arrive from outside whenever there are open jobs and free homes (settings: Game), from nowhere, unless
    ///     the mod limits them;
    ///   - businesses and households react to the prices they face, as in the mod's own city model.
    /// The mod changes it only through <see cref="IGameCity"/>. Grouped numbers stand in for the real game's buildings
    /// and citizens; the point is that, with an effect off, the city behaves as if the mod were not there.
    /// </summary>
    public sealed class GameCity : IGameCity
    {
        private readonly CitySnapshot _identity;
        private readonly Func<ModelParameters> _settings;

        /// <param name="state">The city as in its save; changed in place as days are played.</param>
        /// <param name="identity">Its outside connections and which figures it reports (from its first snapshot).</param>
        /// <param name="settings">The region's settings now (prices and rules can change during play).</param>
        public GameCity(CityModel state, CitySnapshot identity, Func<ModelParameters> settings)
        {
            State = state;
            _identity = identity;
            _settings = settings;
        }

        public CityModel State { get; }
        public string CityId => State.CityId;
        /// <summary>Prices the mod has set, by good. Missing = the game's own price.</summary>
        public SortedDictionary<string, double> ImportPrices { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        public SortedDictionary<string, double> ExportPrices { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Most people of a group who may move in today, as the mod set it. Missing = no limit (unmodded).</summary>
        public SortedDictionary<string, double> ImmigrationLimits { get; } = new SortedDictionary<string, double>(StringComparer.Ordinal);
        /// <summary>Workers of a group coming in from other cities today, and going out to them.</summary>
        public SortedDictionary<string, (double Inbound, double Outbound)> Commuters { get; } = new SortedDictionary<string, (double, double)>(StringComparer.Ordinal);

        public CitySnapshot ReadFigures() => State.ToSnapshot(_identity, 0, null);

        public double DefaultImportPrice(string good) => Good(good)?.WorldPrice ?? 0;
        public double DefaultExportPrice(string good) => Good(good)?.ProducerPrice ?? 0;

        public void SetImportPrice(string good, double? price) => Set(ImportPrices, good, price);
        public void SetExportPrice(string good, double? price) => Set(ExportPrices, good, price);
        public void SetImmigrationLimit(string group, double? peoplePerDay) => Set(ImmigrationLimits, group, peoplePerDay);
        public void SetCommuters(string group, double inbound, double outbound) => Commuters[group] = (Math.Max(0, inbound), Math.Max(0, outbound));

        /// <summary>What the city pays for imports of a good today.</summary>
        public double ImportPrice(string good) => ImportPrices.TryGetValue(good, out var p) ? p : DefaultImportPrice(good);
        /// <summary>What the city's exports of a good fetch today.</summary>
        public double ExportPrice(string good) => ExportPrices.TryGetValue(good, out var p) ? p : DefaultExportPrice(good);

        /// <summary>The game simulates one day.</summary>
        public void AdvanceDay()
        {
            var settings = _settings();
            GoodsDynamics.Step(State, settings, g => ImportPrice(g), g => ExportPrice(g));
            if (State.People.Count == 0) return;
            PeopleDynamics.Employment(State, settings);
            // Commuters from other cities fill open jobs; the city's unemployed find work in other cities.
            foreach (var g in State.People.Values)
            {
                if (!Commuters.TryGetValue(g.GroupId, out var c)) continue;
                var inbound = Math.Min(c.Inbound, g.Vacancies);
                var outbound = Math.Min(c.Outbound, g.Unemployed);
                g.Vacancies -= inbound; State.CommutersIn += inbound;
                g.Unemployed -= outbound; g.Employed += outbound; State.CommutersOut += outbound;
            }
            // Unmodded, people arrive from outside whenever there are jobs and homes; the mod may limit how many.
            PeopleDynamics.Abroad(State, settings.Game.ImmigrationRate, settings.Game.EmigrationThreshold, settings.Game.EmigrationRate,
                                  g => ImmigrationLimits.TryGetValue(g, out var most) ? most : (double?)null);
            PeopleDynamics.BusinessesAndSpending(State, settings, g => ExportPrice(g));
        }

        private GoodDefinition? Good(string id) => _settings().Goods.FirstOrDefault(g => g.Id == id);

        private static void Set(SortedDictionary<string, double> prices, string good, double? price)
        {
            if (price is double p) prices[good] = p;
            else prices.Remove(good);
        }
    }
}
