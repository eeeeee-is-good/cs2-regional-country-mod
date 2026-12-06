using System.Collections.Generic;

namespace Regions.Contracts
{
    /// <summary>The region file: its cities, the links between them, the world connections and the model settings.
    /// Lives in the region folder, never in a save.</summary>
    public sealed class RegionManifest
    {
        public int Version { get; set; } = DataVersion.Current;
        public string RegionId { get; set; } = "";
        public List<CityEntry> Cities { get; set; } = new List<CityEntry>();
        public List<LinkEntry> Links { get; set; } = new List<LinkEntry>();
        public List<WorldGateway> WorldGateways { get; set; } = new List<WorldGateway>();
        public ModelParameters Parameters { get; set; } = new ModelParameters();
    }

    public sealed class CityEntry
    {
        public string CityId { get; set; } = "";
        public string DisplayName { get; set; } = "";
        /// <summary>Which save this city is, so the mod can find its id. Informational until save identity is verified (V-15).</summary>
        public string? SaveRef { get; set; }
        /// <summary>Where the city sits on the region map. A layout only.</summary>
        public Placement? Placement { get; set; }
    }

    public sealed class Placement
    {
        public double OriginXMetres { get; set; }
        public double OriginYMetres { get; set; }
        public double SizeXMetres { get; set; }
        public double SizeYMetres { get; set; }
        public double RotationDegrees { get; set; }
    }

    public sealed class EndpointRef
    {
        public string CityId { get; set; } = "";
        public string EndpointKey { get; set; } = "";
    }

    /// <summary>A road, railway or shipping route between two cities' outside connections, with a declared distance.</summary>
    public sealed class LinkEntry
    {
        public string LinkId { get; set; } = "";
        public EndpointRef A { get; set; } = new EndpointRef();
        public EndpointRef B { get; set; } = new EndpointRef();
        public TransportMode Mode { get; set; }
        public double DistanceKm { get; set; }
        /// <summary>false = goods move from A to B only.</summary>
        public bool Bidirectional { get; set; } = true;
        /// <summary>A broken link carries nothing.</summary>
        public bool Broken { get; set; }
        /// <summary>Goods per day it carries before it starts to get crowded; null = the mode's default (modeCosts).</summary>
        public double? CapacityPerDay { get; set; }
    }

    /// <summary>A city's connection to the world market through one of its outside connections.</summary>
    public sealed class WorldGateway
    {
        public string CityId { get; set; } = "";
        public string EndpointKey { get; set; } = "";
        public TransportMode Mode { get; set; }
        public double DistanceKm { get; set; }
        /// <summary>Goods per day through this connection before it gets crowded; null = the mode's default.</summary>
        public double? CapacityPerDay { get; set; }
    }

    /// <summary>
    /// Every number of the model, with defaults (RegionDefaults). Edit them in the region file or the sandbox. They are
    /// model inputs, not game constants.
    /// </summary>
    public sealed class ModelParameters
    {
        /// <summary>The goods cities make, use and trade.</summary>
        public List<GoodDefinition> Goods { get; set; } = new List<GoodDefinition>();
        /// <summary>The kinds of business, each making one good.</summary>
        public List<IndustryDefinition> Industries { get; set; } = new List<IndustryDefinition>();
        /// <summary>Groups of people, each with its own jobs.</summary>
        public List<PeopleGroup> PeopleGroups { get; set; } = new List<PeopleGroup>();
        public List<ModeCost> ModeCosts { get; set; } = new List<ModeCost>();
        /// <summary>Import tariffs on world goods, at most one per good.</summary>
        public List<ImportTariff> ImportTariffs { get; set; } = new List<ImportTariff>();
        /// <summary>null = no scarcity pricing: suppliers sell any quantity at the producer price.</summary>
        public ScarcityRule? Scarcity { get; set; }
        /// <summary>null = no congestion: freight is the same however busy a link is.</summary>
        public CongestionRule? Congestion { get; set; }
        public PriceRule Prices { get; set; } = new PriceRule();
        public EconomyRule Economy { get; set; } = new EconomyRule();
        public PeopleRule People { get; set; } = new PeopleRule();
        /// <summary>Residents' trips to nearby cities and tourists from abroad (step 9e, simulator only). null = none.</summary>
        public VisitRule? Visits { get; set; } = new VisitRule();
        public ModEffects Effects { get; set; } = new ModEffects();
        public CatchUpRule CatchUp { get; set; } = new CatchUpRule();
        /// <summary>The game stand-in (simulator only).</summary>
        public GameRule Game { get; set; } = new GameRule();
    }

    /// <summary>
    /// Scarcity pricing. When the cities leaning on a supplier want more than its spare, its price rises:
    /// premium = producerPrice x min(MaxPremium, PremiumSlope x max(0, load/spare - 1)).
    /// </summary>
    public sealed class ScarcityRule
    {
        /// <summary>Rise per 100% overload, as a fraction of the producer price (0.25 = +25% at twice the spare).</summary>
        public double PremiumSlope { get; set; }
        /// <summary>Largest rise, as a fraction of the producer price (1.0 = at most double).</summary>
        public double MaxPremium { get; set; }
    }

    /// <summary>
    /// Congestion: freight on a link or world connection rises with how busy it is, with no hard limit:
    ///   multiplier = min(MaxMultiplier, 1 + Alpha x (flow / capacity) ^ Power)
    /// Almost flat when quiet, Alpha dearer at capacity, steeply dearer beyond it, never above MaxMultiplier.
    /// (The standard traffic engineering curve; defaults 0.15 and 4.)
    /// </summary>
    public sealed class CongestionRule
    {
        public double Alpha { get; set; } = 0.15;
        public double Power { get; set; } = 4;
        /// <summary>Most freight can grow, as a multiple of normal freight.</summary>
        public double MaxMultiplier { get; set; } = 4;
    }

    /// <summary>Customs on world goods of one resource: worldProducerPrice x AdValoremPercent/100 + SpecificPerUnit.
    /// Never charged on trade between the region's cities.</summary>
    public sealed class ImportTariff
    {
        public string ResourceId { get; set; } = "";
        public double AdValoremPercent { get; set; }
        public double SpecificPerUnit { get; set; }
    }

    public sealed class ModeCost
    {
        public TransportMode Mode { get; set; }
        /// <summary>Charged once per link travelled.</summary>
        public double FixedCost { get; set; }
        public double CostPerKm { get; set; }
        /// <summary>Goods per day a link of this mode carries before it gets crowded, unless the link says otherwise.</summary>
        public double CapacityPerDay { get; set; } = 1000;
    }
}
