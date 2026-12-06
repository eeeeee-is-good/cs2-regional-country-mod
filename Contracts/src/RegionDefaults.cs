using System.Collections.Generic;

namespace Regions.Contracts
{
    /// <summary>
    /// The default settings for a new region. Every number here is a model input you can change in the region file or
    /// the sandbox; none of them is a game constant. Scarcity pricing and congestion are off by default here (the sandbox
    /// switches them on).
    /// </summary>
    public static class RegionDefaults
    {
        public const string Steel = "Steel";

        public static ModelParameters Parameters() => new ModelParameters
        {
            Goods = { SteelGood() },
            Industries = { SteelMill() },
            PeopleGroups =
            {
                new PeopleGroup { Id = "basic", Name = "Basic education", DefaultPopulation = 3000 },
                new PeopleGroup { Id = "skilled", Name = "Skilled", DefaultPopulation = 2000 },
                new PeopleGroup { Id = "graduate", Name = "Highly educated", DefaultPopulation = 1000 },
            },
            ModeCosts =
            {
                new ModeCost { Mode = TransportMode.Road, FixedCost = 2, CostPerKm = 0.1, CapacityPerDay = 1000 },
                new ModeCost { Mode = TransportMode.Rail, FixedCost = 18, CostPerKm = 0.04, CapacityPerDay = 3000 },
                new ModeCost { Mode = TransportMode.Ship, FixedCost = 30, CostPerKm = 0.01, CapacityPerDay = 8000 },
            },
        };

        public static GoodDefinition SteelGood() => new GoodDefinition
        {
            Id = Steel, Name = "Steel", ProducerPrice = 100, WorldPrice = 128, PriceSensitivity = 0.8,
            // Air is left out for bulk goods: a model choice, not a game rule.
            Modes = { TransportMode.Road, TransportMode.Rail, TransportMode.Ship },
        };

        public static IndustryDefinition SteelMill() => new IndustryDefinition
        {
            Id = "steel-mill", Name = "Steel mill", Good = Steel, CapacityPerCompany = 300,
            JobsPerUnit = { ["basic"] = 1.2, ["skilled"] = 0.6, ["graduate"] = 0.2 },
        };
    }
}
