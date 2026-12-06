using Regions.Contracts;

namespace Regions.Playground;

/// <summary>
/// The sandbox's editable region, as the browser holds it: the cities and links on the map, and every setting of the
/// model (goods, industries, people groups, transport costs, tariffs, rules). Positions are map kilometres, a layout
/// only. The server is stateless: the browser posts the whole model and gets the engine's analysis back.
/// </summary>
public sealed class PlaygroundModel
{
    public List<PlaygroundCity> Cities { get; set; } = new();
    public List<PlaygroundLink> Links { get; set; } = new();
    /// <summary>Every number of the model. Defaults: RegionDefaults, with scarcity pricing on.</summary>
    public ModelParameters Settings { get; set; } = Playground.DefaultSettings();
}

public sealed class PlaygroundCity
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>What the city makes and uses, by good id. A good missing here is one the city does not report.</summary>
    public Dictionary<string, PlaygroundGood> Goods { get; set; } = new();
    /// <summary>Distance from this city's road gate to the world market; null = no world connection.</summary>
    public double? WorldGatewayKm { get; set; }
    /// <summary>Imports per day through the world connection before it gets crowded; null = the road default.</summary>
    public double? WorldCapacityPerDay { get; set; }
    /// <summary>People living here, split across the people groups like their default populations; null = the groups' defaults.</summary>
    public double? Population { get; set; }
    /// <summary>Homes, in people; null = population x people.initialHousingRatio.</summary>
    public double? Homes { get; set; }
    /// <summary>Land zoned for homes, in people: homes are only built up to this; null = homes x people.zonedHousingRatio.</summary>
    public double? ZonedHomes { get; set; }
    /// <summary>Land zoned for companies per zone (extraction, industrial, commercial, office), in company slots, built or
    /// not (step 9d). A null zone = its companies x economy.initialSpaceRatio (initialExtractionLandRatio for extractors).
    /// What is built on it is the companies of that zone's industries.</summary>
    public ZoneFigures? Zoned { get; set; }
    /// <summary>A city read from the game (plan step 12): its name there and its outside connections. null = made up in
    /// the sandbox. A region can only be saved to the game with game cities.</summary>
    public PlaygroundGameCity? Game { get; set; }
}

/// <summary>A real city, as the mod read it in the game.</summary>
public sealed class PlaygroundGameCity
{
    /// <summary>The city's name in the game: the mod finds the loaded city in a region by it (CityEntry.SaveRef).</summary>
    public string SaveRef { get; set; } = "";
    /// <summary>Its transport outside connections (V-06, V-08).</summary>
    public List<GameConnection> Connections { get; set; } = new();
    /// <summary>The connection its world trade goes through; null = its first road connection.</summary>
    public string? WorldEndpoint { get; set; }
}

public sealed class GameConnection
{
    public string Key { get; set; } = "";
    public List<TransportMode> Modes { get; set; } = new();
}

/// <summary>Per game day. null means unknown, never zero.</summary>
public sealed class PlaygroundGood
{
    public double? Output { get; set; }
    public double? InputUse { get; set; }
    public double? Capacity { get; set; }
    /// <summary>Companies making this good; null = worked out from capacity and the industry's capacity per company.</summary>
    public int? Companies { get; set; }
}

public sealed class PlaygroundLink
{
    public string Id { get; set; } = "";
    public string A { get; set; } = "";
    public string B { get; set; } = "";
    public TransportMode Mode { get; set; }
    public double DistanceKm { get; set; }
    /// <summary>UI only: the browser keeps the distance equal to the map distance while this is true.</summary>
    public bool AutoDistance { get; set; }
    /// <summary>Goods move from A to B only.</summary>
    public bool OneWay { get; set; }
    public bool Broken { get; set; }
    /// <summary>Goods per day before it gets crowded; null = the mode's default.</summary>
    public double? CapacityPerDay { get; set; }
    /// <summary>Game cities only: which of A's (and B's) outside connections the link leaves from; null = the first of
    /// the link's mode.</summary>
    public string? EndpointA { get; set; }
    public string? EndpointB { get; set; }
}
