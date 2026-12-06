using System.Collections.Generic;

namespace Regions.Contracts
{
    /// <summary>A good that cities make, use and trade. Edit, add or remove goods in the region's settings.</summary>
    public sealed class GoodDefinition
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>A region city's price at its own gate, before freight.</summary>
        public double ProducerPrice { get; set; }
        /// <summary>The world market's price, before freight to the city: what importing costs.</summary>
        public double WorldPrice { get; set; }
        /// <summary>What the world pays for a city's exports: the game's fixed price for the good (ResourceData.m_Price,
        /// CS2 1.7.0f1), paid in full when the goods arrive, with no freight taken off. null = the producer price.</summary>
        public double? ExportPrice { get; set; }
        /// <summary>Transport modes this good can travel by.</summary>
        public List<TransportMode> Modes { get; set; } = new List<TransportMode>();
        /// <summary>How strongly households cut back when it gets dearer: 0 = not at all (food), 1 = a lot (luxuries).</summary>
        public double PriceSensitivity { get; set; } = 0.8;
        /// <summary>Raw, part or finished. Not set (null) = as before step 9c: a city's reported use is split between
        /// businesses and households (economy.businessShareOfUse), so older regions keep their numbers. Raw goods and
        /// parts have no household use: what a city uses of them is its factories' inputs plus other business use (for
        /// example construction).</summary>
        public GoodStage? Stage { get; set; }
        /// <summary>A finished good's use per person per day by households, at the price and spending they had at the
        /// start; it then follows spending per person and price, as household use does. Finished goods only; 0 = none.</summary>
        public double HouseholdUsePerPerson { get; set; }
    }

    /// <summary>A kind of business that makes one good. Cities have a number of companies of each industry.</summary>
    public sealed class IndustryDefinition
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>The good it makes.</summary>
        public string Good { get; set; } = "";
        /// <summary>Most a typical company makes per day.</summary>
        public double CapacityPerCompany { get; set; }
        /// <summary>Jobs per unit made per day, by people group id.</summary>
        public Dictionary<string, double> JobsPerUnit { get; set; } = new Dictionary<string, double>();
        /// <summary>Other goods used up per unit made, by good id (a supply chain). Empty = no inputs.</summary>
        public Dictionary<string, double> InputsPerUnit { get; set; } = new Dictionary<string, double>();
    }

    /// <summary>A group of people with the same kind of jobs (for example by education).</summary>
    public sealed class PeopleGroup
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        /// <summary>People in this group in a new city that reports no population.</summary>
        public double DefaultPopulation { get; set; }
    }

    /// <summary>How fast the prices cities actually pay may move toward what the engine says.</summary>
    public sealed class PriceRule
    {
        /// <summary>Largest move per period, as a share of the good's producer price (0.02 = 2%).</summary>
        public double MaxStepFraction { get; set; } = 0.02;
    }

    /// <summary>How businesses and households react to prices, per period. Simulator and closed-city numbers.</summary>
    public sealed class EconomyRule
    {
        /// <summary>How strongly output follows the selling price, below capacity.</summary>
        public double SupplyElasticity { get; set; } = 0.6;
        /// <summary>Share of the gap to the wanted level closed each period (1 = at once).</summary>
        public double Adjustment { get; set; } = 0.3;
        /// <summary>Largest output change per period, as a share of capacity.</summary>
        public double MaxOutputStep { get; set; } = 0.1;
        /// <summary>Share of a city's reported use of a good that is used by its businesses (follows production, not price).
        /// The rest is households, who react to price.</summary>
        public double BusinessShareOfUse { get; set; } = 0.5;
        /// <summary>Selling above the producer price by more than this share attracts new companies...</summary>
        public double EntryPremium { get; set; } = 0.02;
        /// <summary>...but only when existing companies are this busy (output / capacity).</summary>
        public double EntryUtilisation { get; set; } = 0.8;
        /// <summary>Most new companies per period, as a share of the existing ones.</summary>
        public double CompanyGrowth { get; set; } = 0.02;
        /// <summary>Below this utilisation, companies close.</summary>
        public double ExitUtilisation { get; set; } = 0.6;
        /// <summary>Most closures per period, as a share of the existing companies.</summary>
        public double CompanyShrink { get; set; } = 0.01;
        /// <summary>Industrial buildings at the start, as a multiple of the companies they hold. New companies need room.</summary>
        public double InitialSpaceRatio { get; set; } = 1.5;
        /// <summary>A city that cannot export keeps this much spare above what it sells (0.1 = 10%), so small changes in
        /// what its neighbours buy do not leave it short.</summary>
        public double SalesHeadroom { get; set; } = 0.1;
    }

    /// <summary>
    /// What the mod changes in the loaded city, each with an off switch and a maximum size. With an effect off, the loaded
    /// city behaves as in the unmodded game for that part. Each one needs a verified game hook (docs/GAME_HOOKS.md).
    /// </summary>
    public sealed class ModEffects
    {
        /// <summary>What the loaded city pays for imports is raised to the region's price when that is dearer than the
        /// game's own (V-17: the game's import cost can only be raised, by rewriting the connection's buy cost upward).
        /// When the region's price is lower, nothing is applied; the region's price is only reported.</summary>
        public bool ImportPrices { get; set; } = true;
        /// <summary>Has no effect: the game pays a fixed price for every export and has no city-local export price the mod
        /// could set (V-36 is false in CS2 1.7.0f1). The region's selling price is only reported. Kept so region files
        /// that have it still load.</summary>
        public bool ExportPrices { get; set; } = true;
        /// <summary>Most the mod moves the loaded city's import price away from the game's own, either way, as a share of it
        /// (1 = from the good's fixed price up to double). Never below the good's fixed price: the game's import cost is
        /// the fixed price plus a trade cost the mod rewrites, which cannot be negative (V-17).</summary>
        public double MaxPriceChange { get; set; } = 1.0;
        /// <summary>The loaded city can only take in people the region has to spare: migrants from linked cities and a
        /// trickle from abroad (V-33). Off: people arrive from nowhere, as in the unmodded game.</summary>
        public bool ImmigrationLimit { get; set; } = true;
        /// <summary>Workers commute between the loaded city and linked cities nearby (V-24).</summary>
        public bool Commuters { get; set; } = true;
        /// <summary>When a city loads, it catches up on what happened while it was closed: companies leave (V-34),
        /// households move out (V-35), demand is raised for industries that grew (V-21). Limits: catchUp.</summary>
        public bool CatchUp { get; set; } = true;
    }

    /// <summary>How far a city may catch up each time it loads. What is left is caught up on later loads.</summary>
    public sealed class CatchUpRule
    {
        /// <summary>Most of an industry's companies that may leave per load (at least one, when any should).</summary>
        public double MaxCompanyShare { get; set; } = 0.15;
        /// <summary>Most of a people group that may move out per load.</summary>
        public double MaxHouseholdShare { get; set; } = 0.10;
        /// <summary>Companies leaving and households moving out are spread over this many first days.</summary>
        public int SpreadDays { get; set; } = 3;
        /// <summary>How long demand stays raised for an industry that grew while the city was closed.</summary>
        public int DemandBoostDays { get; set; } = 30;
    }

    /// <summary>
    /// How the unmodded game behaves, for the game stand-in that plays the loaded city in the simulator. SIMULATOR ONLY:
    /// in CS2 the game itself does this. Exports fetch the good's fixed price (its export price); imports cost the world
    /// price, rising with how much the city imports; people arrive from outside whenever there are jobs and homes.
    /// </summary>
    public sealed class GameRule
    {
        /// <summary>
        /// Imports get dearer the more the city imports. In CS2 (TradeSystem, 1.7.0f1) the import cost is the good's fixed
        /// price plus the connection's trade cost, whose distance cost is multiplied by max(50, sqrt(net imports)) per good
        /// and mode, for the whole city. An approximation of that shape, per good for the whole city:
        ///   import price = export price + (world price - export price) x max(1, sqrt(net imports per day / this)).
        /// So up to this many units a day the city pays the world price; beyond it the part above the fixed price grows
        /// with the square root of its imports. (2500 = 50 squared; the game's units are not mapped to the model's.)
        /// </summary>
        public double ImportVolumeThreshold { get; set; } = 2500;
        /// <summary>Share of open jobs filled each day by people arriving from outside the city (homes permitting).</summary>
        public double ImmigrationRate { get; set; } = 0.2;
        /// <summary>Above this unemployment rate, some of the unemployed leave each day...</summary>
        public double EmigrationThreshold { get; set; } = 0.10;
        /// <summary>...this share of them.</summary>
        public double EmigrationRate { get; set; } = 0.02;
    }

    /// <summary>Jobs, homes, commuting and migration, per period.</summary>
    public sealed class PeopleRule
    {
        /// <summary>Share of people employed at the start, when a city's jobs are not reported; sizes its local jobs (shops
        /// and services: the jobs not tied to the simulated industries).</summary>
        public double InitialEmploymentRate { get; set; } = 0.95;
        /// <summary>Local jobs per person are at least this, when a city's jobs are not reported. A city whose industries
        /// alone employ everyone still has shops and services, so it does not empty out when its industry shrinks.</summary>
        public double MinLocalJobShare { get; set; } = 0.4;
        /// <summary>Homes at the start, as a share of the population, when a city's homes are not reported.</summary>
        public double InitialHousingRatio { get; set; } = 1.05;
        /// <summary>Land zoned for homes at the start, as a multiple of the homes, when a city's zoning is not reported.
        /// Homes are only built on zoned land; a closed city never zones more by itself.</summary>
        public double ZonedHousingRatio { get; set; } = 1.2;
        /// <summary>Most new homes per period, as a share of the homes (housing demand, on land the player zoned). Homes
        /// are built only where jobs are open, unemployment is low and few homes are free; they never shrink.</summary>
        public double HousingGrowth { get; set; } = 0.003;
        /// <summary>Homes are built while fewer than this share of the homes are free...</summary>
        public double FreeHousingTarget { get; set; } = 0.05;
        /// <summary>...and unemployment is below this.</summary>
        public double HousingDemandUnemployment { get; set; } = 0.08;
        /// <summary>Most of a group that may leave a closed city per period: moves to other closed cities and departures
        /// abroad together; moves into the loaded city are held to the same share. People leaving the loaded city are not
        /// capped: the game itself decides that.</summary>
        public double MaxDepartureShare { get; set; } = 0.01;
        /// <summary>Daily commuting is possible over a direct link no longer than this.</summary>
        public double CommuteMaxKm { get; set; } = 60;
        /// <summary>Share of the unemployment gap times the group that moves to a linked city per period.</summary>
        public double MigrationRate { get; set; } = 0.25;
        /// <summary>People only move for a gap in unemployment larger than this; only the part above it counts. Movers take
        /// their local jobs with them, so small gaps close slowly and would otherwise keep people sloshing between cities.</summary>
        public double MigrationMinGap { get; set; } = 0.01;
        /// <summary>Most of a group that may leave a city for another per period.</summary>
        public double MaxMigrationShare { get; set; } = 0.02;
        /// <summary>Arrivals from abroad per period, as a share of open jobs (needs free homes).</summary>
        public double ImmigrationRate { get; set; } = 0.05;
        /// <summary>Above this unemployment rate, some of the unemployed leave the country each period...</summary>
        public double EmigrationThreshold { get; set; } = 0.10;
        /// <summary>...this share of them.</summary>
        public double EmigrationRate { get; set; } = 0.02;
        /// <summary>What an unemployed person spends, relative to an employed one.</summary>
        public double UnemployedSpending { get; set; } = 0.6;
        /// <summary>How much room one daily commuter takes on a link, in goods per day (for congestion).</summary>
        public double CommuterLoad { get; set; } = 0.2;
    }
}
