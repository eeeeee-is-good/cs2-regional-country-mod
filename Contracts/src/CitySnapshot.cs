using System.Collections.Generic;

namespace Regions.Contracts
{
    /// <summary>Version number written in every data file. Bump it when an old file can no longer be read as-is.</summary>
    public static class DataVersion
    {
        public const int Current = 2;
    }

    /// <summary>
    /// What one city last reported: one file per city in the region folder, replaced each time the city publishes.
    /// Written by the mod when a city is saved, or by the simulator. A null number means unknown, never zero.
    /// </summary>
    public sealed class CitySnapshot
    {
        public int Version { get; set; } = DataVersion.Current;

        /// <summary>The city's id in the region file.</summary>
        public string CityId { get; set; } = "";

        /// <summary>How many times this city has published, starting at 1.</summary>
        public int Seq { get; set; }

        /// <summary>In-game days since the city started; null if not known.</summary>
        public double? GameDays { get; set; }

        /// <summary>Sorted by ResourceId.</summary>
        public List<ResourceObservation> Resources { get; set; } = new List<ResourceObservation>();

        /// <summary>Sorted by EndpointKey.</summary>
        public List<OutsideConnectionInfo> OutsideConnections { get; set; } = new List<OutsideConnectionInfo>();

        /// <summary>People by group (settings: PeopleGroups), sorted by GroupId. Empty = not reported (V-23).</summary>
        public List<GroupObservation> People { get; set; } = new List<GroupObservation>();

        /// <summary>Homes, counted in people. null = not reported.</summary>
        public double? Housing { get; set; }

        /// <summary>Homes the player has zoned for, built or not, counted in people. Homes are only built up to this.
        /// null = not reported (then Housing x PeopleRule.ZonedHousingRatio).</summary>
        public double? ZonedHomes { get; set; }

        /// <summary>Land zoned for companies, built or not, per zone, in company slots (V-37). Companies only open into the
        /// free part. null (or a null zone) = not reported (then its companies x Economy.InitialSpaceRatio).</summary>
        public ZoneFigures? ZonedLand { get; set; }

        /// <summary>Demand per zone, -100 to 100: the game's own (V-38, read only) or, in a published estimate, the mod's
        /// ESTIMATE of it. Never written to the game. null = not reported.</summary>
        public ZoneDemand? Demand { get; set; }

        /// <summary>Visiting per day (step 9e): ESTIMATES. From the game the mod only reads them (V-42, read only: tourists
        /// from the city's Tourism figures, residents away on Travel leisure trips) and never creates visitors. null = not
        /// reported.</summary>
        public VisitFigures? Visits { get; set; }
    }

    /// <summary>
    /// One city's visiting per day (step 9e), all ESTIMATES. Visitors are not people moving: nobody here counts toward a
    /// population. The spending figures are already in the reported use of the visit good (VisitRule.Good): SpendingIn is
    /// added to it, SpendingAway taken off it.
    /// </summary>
    public sealed class VisitFigures
    {
        /// <summary>Residents on a day trip to another city.</summary>
        public double? DayTripsOut { get; set; }
        /// <summary>Residents away on an overnight stay in another city.</summary>
        public double? OvernightStaysOut { get; set; }
        /// <summary>Residents of the region's other cities visiting here (day trips and overnight stays).</summary>
        public double? VisitorsIn { get; set; }
        /// <summary>Tourists from abroad here.</summary>
        public double? TouristsIn { get; set; }
        /// <summary>Units of the visit good bought here by visitors and tourists.</summary>
        public double? SpendingIn { get; set; }
        /// <summary>Units of the visit good residents spent away instead of here.</summary>
        public double? SpendingAway { get; set; }

        public VisitFigures Copy() => new VisitFigures
        {
            DayTripsOut = DayTripsOut, OvernightStaysOut = OvernightStaysOut, VisitorsIn = VisitorsIn, TouristsIn = TouristsIn,
            SpendingIn = SpendingIn, SpendingAway = SpendingAway,
        };
    }

    /// <summary>One number per kind of company land (step 9d). null = not known.</summary>
    public sealed class ZoneFigures
    {
        public double? Extraction { get; set; }
        public double? Industrial { get; set; }
        public double? Commercial { get; set; }
        public double? Office { get; set; }

        public double? Get(ZoneType zone) => zone switch
        {
            ZoneType.Extraction => Extraction,
            ZoneType.Commercial => Commercial,
            ZoneType.Office => Office,
            _ => Industrial,
        };

        public void Set(ZoneType zone, double? value)
        {
            switch (zone)
            {
                case ZoneType.Extraction: Extraction = value; break;
                case ZoneType.Commercial: Commercial = value; break;
                case ZoneType.Office: Office = value; break;
                default: Industrial = value; break;
            }
        }

        public ZoneFigures Copy() => new ZoneFigures { Extraction = Extraction, Industrial = Industrial, Commercial = Commercial, Office = Office };
    }

    /// <summary>
    /// Demand per zone, -100 (nobody wants to open here) to 100, in the shape of the game's demand bars (V-38): residential,
    /// commercial, industrial and office. Extraction has none: in CS2 extractors spawn whenever a lot is free. In the
    /// simulator and the mod these are ESTIMATES, worked out from what drives growth (PeopleDynamics.Demand); in the game
    /// the mod only reads the game's own figures to compare, and never writes or fakes them.
    /// </summary>
    public sealed class ZoneDemand
    {
        public double Residential { get; set; }
        public double Commercial { get; set; }
        public double Industrial { get; set; }
        public double Office { get; set; }

        public ZoneDemand Copy() => new ZoneDemand { Residential = Residential, Commercial = Commercial, Industrial = Industrial, Office = Office };
    }

    /// <summary>One people group in one city. null = not reported.</summary>
    public sealed class GroupObservation
    {
        public string GroupId { get; set; } = "";
        public double? Population { get; set; }
        public double? Employed { get; set; }
        public double? Jobs { get; set; }
    }

    /// <summary>One good in one city, per in-game day. A figure is either known and used, or null and ignored.</summary>
    public sealed class ResourceObservation
    {
        public string ResourceId { get; set; } = "";
        public double? RealizedOutputPerGameDay { get; set; }
        public double? InputUsePerGameDay { get; set; }
        /// <summary>How much the city could make. null = unknown, so the offer is not capped.</summary>
        public double? CapacityEstimatePerGameDay { get; set; }
        public int? ProducerCompanyCount { get; set; }
    }

    public sealed class OutsideConnectionInfo
    {
        /// <summary>Stable key for this connection within its city. Never an ECS entity index (V-08).</summary>
        public string EndpointKey { get; set; } = "";
        public ConnectionKind Kind { get; set; }
        /// <summary>Modes for Kind=Transport; empty for utilities.</summary>
        public List<TransportMode> TransportModes { get; set; } = new List<TransportMode>();
    }
}
