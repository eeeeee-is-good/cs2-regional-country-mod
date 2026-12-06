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
        /// <summary>A finished good's or a service's use per person per day by households, at the price and spending they
        /// had at the start; it then follows spending per person and price, as household use does. Finished goods and
        /// services only; 0 = none.</summary>
        public double HouseholdUsePerPerson { get; set; }
        /// <summary>Use per resident per day by businesses the model does not simulate (construction, workshops, small
        /// firms), any stage. The sandbox works out a city's use of every good from its population with this and
        /// HouseholdUsePerPerson, plus its own factories' inputs. In every city with people, business use then follows the
        /// population (GoodsDynamics.FollowPopulation). 0 = none.</summary>
        public double BusinessUsePerPerson { get; set; }
        /// <summary>Nothing physical moves (step 9d: office services; CS2 1.7.0f1 V-41: weightless goods have no stock, no
        /// truck and no path). Traded between cities and with the world with no freight and no congestion, in any mode
        /// (Modes is ignored), and it adds nothing to a link or world connection. Tariffs still apply.</summary>
        public bool Weightless { get; set; }
        /// <summary>Sold only in the city that makes it: never traded between cities or with the world (step 9d: the shops'
        /// services, meals, lodging and entertainment). A city without shops for it leaves that spending unserved, which
        /// shows as commercial demand.</summary>
        public bool Local { get; set; }
        /// <summary>Shops' services only (step 9d): the shops' work of selling finished goods to the city's households, as a
        /// share of their value at the producer price, counts as households' use of this good (by value at its own producer
        /// price). So shop sales follow what residents spend on goods and services. The goods themselves are the
        /// households' use of them (bought by the city), not counted again. 0 = none.</summary>
        public double RetailShare { get; set; }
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
        /// <summary>The zoned land its companies need (step 9d); it grows only into free land of this zone. Extraction:
        /// opens whenever a lot is free and its companies are busy (CS2: extractors spawn whenever a lot is free).
        /// Industrial: grows for local demand for its good. Commercial (shops): sells to the city's households, grows with
        /// their spending. Office: grows for demand for its good where graduates are free. Not set = industrial.</summary>
        public ZoneType Zone { get; set; } = ZoneType.Industrial;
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
        /// <summary>Not used since step 9d: companies no longer open on a selling-price premium (in CS2 industry grows for
        /// local demand only). Kept so region files that have it still load.</summary>
        public double EntryPremium { get; set; } = 0.02;
        /// <summary>Demand for a zone's companies (step 9d) is positive when they are asked for more than this share of
        /// their capacity (local use, or sales for shops), +100 at full capacity; an extractor opens only when its
        /// companies are this busy (output / capacity).</summary>
        public double EntryUtilisation { get; set; } = 0.8;
        /// <summary>Most new companies per period, as a share of the existing ones.</summary>
        public double CompanyGrowth { get; set; } = 0.02;
        /// <summary>Most new companies per period at full demand, at least, however few the industry has (a city's first
        /// companies of an industry open at this rate too). Like the game, where a lot fills soon after demand appears.
        /// 0 = only CompanyGrowth, and a city never starts an industry it does not have.</summary>
        public double MinCompanyGrowth { get; set; } = 0.2;
        /// <summary>A closed city's industry grows for what the region's other cities buy from it as well as for its own
        /// use (offices always do: nothing has to travel). false = its own use only, as CS2 itself does for the loaded
        /// city (IndustrialDemandSystem counts local demand only).</summary>
        public bool RegionalOrdersCount { get; set; } = true;
        /// <summary>Below this utilisation, companies close; demand is negative when they are asked for less than this
        /// share of their capacity (-100 at nothing).</summary>
        public double ExitUtilisation { get; set; } = 0.6;
        /// <summary>Most closures per period, as a share of the existing companies.</summary>
        public double CompanyShrink { get; set; } = 0.01;
        /// <summary>Zoned land at the start, per zone (extraction, industrial, commercial, office), as a multiple of the
        /// companies in it, when a city's zoning is not reported. New companies need free land of their own zone.</summary>
        public double InitialSpaceRatio { get; set; } = 1.5;
        /// <summary>The same for extractors' land (farms, mines, oil wells). In CS2 extractors fill every free lot of an
        /// industry area, so a city's extraction land at the start is what its extractors use: 1 = no free lots until the
        /// player zones more.</summary>
        public double InitialExtractionLandRatio { get; set; } = 1.0;
        /// <summary>A city with people that reports no shops gets shops sized to its residents' spending, this busy (sales /
        /// capacity). Between ExitUtilisation and EntryUtilisation, so commercial demand starts at 0.</summary>
        public double InitialShopUtilisation { get; set; } = 0.75;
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
        /// <summary>Share of people employed at the start, when a city's jobs are not reported; sizes its other local jobs
        /// (businesses the model does not simulate), on top of its industries, shops, offices and city services.</summary>
        public double InitialEmploymentRate { get; set; } = 0.95;
        /// <summary>Local jobs (city services, shops and other local businesses) per person are at least this at the start,
        /// when a city's jobs are not reported: other local jobs make up what city services and shops do not.</summary>
        public double MinLocalJobShare { get; set; } = 0.4;
        /// <summary>City services (step 9d: schools, hospitals, police, transit, the city's own jobs): jobs per home, homes
        /// counted in people, split over the people groups like the city's people when it is set up. They grow as homes are built
        /// and stay when people leave (the buildings stay), so a city whose industry dies shrinks and then holds.</summary>
        public double ServiceJobsPerHome { get; set; } = 0.3;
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

    /// <summary>
    /// Visiting (step 9e), per period. SIMULATOR ONLY: in the game the mod only reads and estimates visiting, never creates
    /// it (V-42). Residents take day trips (shopping, leisure) and overnight stays in linked cities nearby, and tourists come
    /// from abroad. What they spend on the visit good (the shops' services; lodging is part of it) moves from their home
    /// city's use to the visited city's, so shop sales, shop jobs and commercial demand follow; between the region's cities
    /// nothing is counted twice and nothing is lost. Visitors are not migrants: nobody moves, and populations never change.
    ///   - A city's trips: residents x DayTripShare day trips and residents x OvernightShare overnight stays a period, when
    ///     at least one linked city within TripMaxKm has shops; split over those cities by their pull, attraction / (1 +
    ///     km / DistanceDecayKm), where a city's attraction is its shops' capacity for the visit good (more shops, more
    ///     visitors; nearer, more visitors).
    ///   - Tourists from abroad: TouristRate x the city's attraction, a day; each spends TouristSpending there.
    ///   - Each visitor on a link takes TripLoad of its room (like commuters), so busy tourist routes make freight dearer.
    /// The loaded city (the game stand-in) plays the game's own trips and tourists with these rates: its residents travel out
    /// whatever lies beyond (CS2's Travel leisure trips go to any outside connection) and nobody from the closed cities is
    /// added to it (CS2 spawns its tourists itself). The mod reads its residents' trips out and credits the closed cities in
    /// reach with their spending.
    /// </summary>
    public sealed class VisitRule
    {
        /// <summary>The good visitors and tourists spend on (default the shops' services). Empty, or not in the goods list,
        /// = no visiting at all.</summary>
        public string Good { get; set; } = "Services";
        /// <summary>Share of a city's residents who take a day trip (shopping, leisure) to a linked city each period.</summary>
        public double DayTripShare { get; set; } = 0.02;
        /// <summary>Share of a city's residents away on an overnight stay in a linked city each period.</summary>
        public double OvernightShare { get; set; } = 0.002;
        /// <summary>Trips go over a direct link no longer than this (the shortest when there are several).</summary>
        public double TripMaxKm { get; set; } = 100;
        /// <summary>A destination's pull is its attraction / (1 + km / this): at this distance it draws half as many.</summary>
        public double DistanceDecayKm { get; set; } = 50;
        /// <summary>What a day visitor spends on the visit good where they go, in units, taken from their home city's use.</summary>
        public double DayTripSpending { get; set; } = 0.5;
        /// <summary>What an overnight visitor spends where they stay (lodging included), in units a night, taken from their
        /// home city's use.</summary>
        public double OvernightSpending { get; set; } = 1.5;
        /// <summary>Tourists from abroad a day, per unit of a city's attraction (its shops' capacity for the visit good a day).
        /// They add spending but not people.</summary>
        public double TouristRate { get; set; } = 0.01;
        /// <summary>What a tourist from abroad spends a day on the visit good (lodging included), in units.</summary>
        public double TouristSpending { get; set; } = 1.5;
        /// <summary>How much room one visitor takes on a link, in goods per day (for congestion), as PeopleRule.CommuterLoad.</summary>
        public double TripLoad { get; set; } = 0.2;
        /// <summary>How strongly a city's own shops keep its residents at home: the share who travel is scaled by
        /// destinations' pull / (destinations' pull + this x the home city's attraction). 0 = everyone who would travel
        /// does (as in step 9e), so a big city's trips all land on a small neighbour; 1 = home competes like a destination
        /// next door.</summary>
        public double HomeWeight { get; set; } = 1.0;
    }
}
