using System.Collections.Generic;
using System.Linq;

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

        /// <summary>
        /// A region with supply chains, raw goods to parts to finished goods (step 9c):
        ///   grain (raw) -> food (finished): farms and food plants;
        ///   ore (raw) -> steel (part): mines and steel mills;
        ///   oil (raw) -> plastics (part): oil wells and plastics plants;
        ///   steel and plastics -> cars (finished): car factories, a good with two inputs.
        /// People buy the finished goods (food and cars, per person); raw goods and parts are used by factories and other
        /// businesses. Prices, amounts and jobs are model inputs, not game values.
        /// </summary>
        public static ModelParameters Chains()
        {
            var p = Parameters();
            var steel = p.Goods.Single(g => g.Id == Steel);
            steel.Stage = GoodStage.Part;
            Good(p, "Grain", "Grain", 30, 40, 0.2, GoodStage.Raw);
            Good(p, "Food", "Food", 60, 80, 0.2, GoodStage.Finished, perPerson: 0.05);
            Good(p, "Ore", "Ore", 20, 28, 0, GoodStage.Raw);
            Good(p, "Oil", "Oil", 40, 52, 0, GoodStage.Raw);
            Good(p, "Plastics", "Plastics", 80, 96, 0.5, GoodStage.Part);
            // A car is a dear, finished good: households cut back a lot when it gets dearer. Its world price is only 10%
            // above the region's, so a car city by a port does not export at a profit (the world pays 440 minus freight).
            Good(p, "Cars", "Cars", 400, 440, 1.0, GoodStage.Finished, perPerson: 0.005);
            p.Industries.Clear();
            p.Industries.Add(Industry("farm", "Farm", "Grain", 400, basic: 0.5, skilled: 0.1, graduate: 0));
            p.Industries.Add(Industry("food-plant", "Food plant", "Food", 300, basic: 0.8, skilled: 0.4, graduate: 0.1, inputs: ("Grain", 1.0)));
            p.Industries.Add(Industry("ore-mine", "Ore mine", "Ore", 500, basic: 0.6, skilled: 0.2, graduate: 0));
            p.Industries.Add(Industry("steel-mill", "Steel mill", "Steel", 300, basic: 1.2, skilled: 0.6, graduate: 0.2, inputs: ("Ore", 2.0)));
            p.Industries.Add(Industry("oil-well", "Oil well", "Oil", 400, basic: 0.4, skilled: 0.2, graduate: 0));
            p.Industries.Add(Industry("plastics-plant", "Plastics plant", "Plastics", 300, basic: 0.6, skilled: 0.4, graduate: 0.1, inputs: ("Oil", 1.5)));
            p.Industries.Add(Industry("car-factory", "Car factory", "Cars", 50, basic: 3, skilled: 2, graduate: 1, inputs: new[] { ("Steel", 2.0), ("Plastics", 1.0) }));
            return p;
        }

        private static void Good(ModelParameters p, string id, string name, double producer, double world, double sensitivity,
                                 GoodStage stage, double perPerson = 0) =>
            p.Goods.Add(new GoodDefinition
            {
                Id = id, Name = name, ProducerPrice = producer, WorldPrice = world, PriceSensitivity = sensitivity,
                Stage = stage, HouseholdUsePerPerson = perPerson,
                Modes = { TransportMode.Road, TransportMode.Rail, TransportMode.Ship },
            });

        private static IndustryDefinition Industry(string id, string name, string good, double capacity, double basic, double skilled,
                                                   double graduate, params (string Good, double PerUnit)[] inputs)
        {
            var i = new IndustryDefinition { Id = id, Name = name, Good = good, CapacityPerCompany = capacity };
            i.JobsPerUnit["basic"] = basic; i.JobsPerUnit["skilled"] = skilled; i.JobsPerUnit["graduate"] = graduate;
            foreach (var (g, n) in inputs) i.InputsPerUnit[g] = n;
            return i;
        }

        public static IndustryDefinition SteelMill() => new IndustryDefinition
        {
            Id = "steel-mill", Name = "Steel mill", Good = Steel, CapacityPerCompany = 300,
            JobsPerUnit = { ["basic"] = 1.2, ["skilled"] = 0.6, ["graduate"] = 0.2 },
        };
    }
}
