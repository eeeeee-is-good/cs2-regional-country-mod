using System;
using System.Collections.Generic;
using Game.City;
using Game.Economy;
using Game.Prefabs;
using Game.Simulation;
using Regions.Contracts;
using Unity.Collections;
using Unity.Entities;

namespace Regions.CS2Integration
{
    /// <summary>One good in the loaded city, per game day, as the game's own statistics have it.</summary>
    internal sealed class GoodReading
    {
        public string Resource = "";
        /// <summary>Production per day (CityProductionStatisticSystem, smoothed; V-11).</summary>
        public int Produced;
        /// <summary>Used by companies as an input, factories and shops together (V-11, V-39).</summary>
        public int UsedByCompanies;
        /// <summary>Bought by households (Consumer.Citizens: purchases, leisure, lodging; V-11).</summary>
        public int UsedByHouseholds;
        /// <summary>Used by city service buildings (Consumer.ServiceUpkeep; V-11).</summary>
        public int UsedByServices;
        /// <summary>Office goods used by industry (Consumer.Industrial; V-11, V-41).</summary>
        public int UsedByIndustry;
        /// <summary>Used by buildings levelling up (Consumer.LevelUp; V-11).</summary>
        public int UsedByLevelUp;
        /// <summary>Net trade with the outside world (Consumer.ImportExport; V-11). Information only.</summary>
        public int ImportExport;
        /// <summary>Companies making it (not shops), with or without a building (CountCompanyDataSystem; V-13).</summary>
        public int ProducerCompanies;
        /// <summary>What those companies can make per day with the workers they have now (V-13).</summary>
        public int ProductionWithCurrentWorkers;
        public int CurrentWorkers;
        public int MaxWorkers;
        /// <summary>Shops selling it (V-13).</summary>
        public int ShopCompanies;
        /// <summary>The game's fixed price (ResourceData.m_Price.x, V-10): what companies trade it at, and what the world pays
        /// for exports (V-36, V-40).</summary>
        public float Price;
        /// <summary>ResourceData.m_Price.y (V-10).</summary>
        public float PriceY;
        /// <summary>0 = weightless (office goods, V-10, V-41).</summary>
        public float Weight;
        public bool Tradable;
        public bool Produceable;
        public bool Material;
        public bool Leisure;

        public int UsedTotal => UsedByCompanies + UsedByHouseholds + UsedByServices + UsedByIndustry + UsedByLevelUp;
        public bool Any => Produced != 0 || UsedTotal != 0 || ImportExport != 0 || ProducerCompanies != 0 || ShopCompanies != 0;
    }

    /// <summary>Everything the mod reads from the loaded city at one moment. Read only: nothing here is written back.</summary>
    internal sealed class CityReading
    {
        public string CityName = "";
        public uint FrameIndex;
        public double GameDays;
        public int Population;
        /// <summary>Citizens of all ages by education level 0 (uneducated) to 4 (highly educated).</summary>
        public int[] Education = new int[5];
        /// <summary>False until the game's household counter has counted the loaded city (its first count after a load is
        /// empty; seen in the step 11 test): education, workers and unemployment are then unknown, not zero.</summary>
        public bool HouseholdsCounted;
        public int Workable;
        public int CityWorkers;
        public float UnemploymentPercent;
        public int Students;
        /// <summary>Homes (households) per density: low, medium, high.</summary>
        public int[] Homes = new int[3];
        public int[] FreeHomes = new int[3];
        public int ResidentialHouseholdDemand;
        public int[] ResidentialBuildingDemand = new int[3];
        public int CommercialBuildingDemand;
        public int IndustrialBuildingDemand;
        public int StorageBuildingDemand;
        public int OfficeBuildingDemand;
        public int CurrentTourists;
        public List<GoodReading> Goods = new List<GoodReading>();
        /// <summary>The city's transport outside connections (V-06, V-07), sorted by key.</summary>
        public List<ConnectionReading> Connections = new List<ConnectionReading>();
    }

    /// <summary>One transport outside connection: highway, railway, harbour or airport (utility connections left out).</summary>
    internal sealed class ConnectionReading
    {
        /// <summary>Stable within the city (V-08): its mode and its position rounded to 10 m, e.g. "road@-1520,430". Never an
        /// entity index.</summary>
        public string Key = "";
        public List<TransportMode> Modes = new List<TransportMode>();
        /// <summary>OutsideConnectionData.m_Type flags (Road 1, Train 2, Air 4, Ship 0x10).</summary>
        public int TypeFlags;
        public float X;
        public float Z;
        /// <summary>The connection trades goods (has a StorageCompany, V-06).</summary>
        public bool Goods;
    }

    /// <summary>
    /// Reads the loaded city through the game's own counting systems, on the main thread. It only calls getters, completes
    /// the one job handle a getter returns before reading, and schedules nothing, so it changes nothing in the game (V-14,
    /// to be confirmed at runtime). Every API is from CS2 1.7.0f1, cited with its row in docs/GAME_HOOKS.md:
    ///   V-12  SimulationSystem.frameIndex; TimeSystem.kTicksPerDay (262,144 frames a day)
    ///   V-13  CitySystem.City; Game.City.Population.m_Population; CountHouseholdDataSystem properties (main-thread copies
    ///         of its last count); CountResidentialPropertySystem.TotalProperties / FreeProperties (int3 by density);
    ///         CountCompanyDataSystem.GetIndustrialCompanyDatas / GetCommercialCompanyDatas(out JobHandle) (the handle is
    ///         completed before reading)
    ///   V-11  CityProductionStatisticSystem.GetConsumptionProductions() (int2: x companies' input use, y production) and
    ///         GetCityResourceUsages() (per consumer): main-thread copies made in its OnUpdate, per game day
    ///         (CityResourceUsage.GetNextStepValue multiplies by kUpdatesPerDay)
    ///   V-10  EconomyUtils.ResourceCount, EconomyUtils.GetResource(index), Resource names
    ///   V-38  ResidentialDemandSystem.householdDemand / buildingDemand; CommercialDemandSystem.buildingDemand;
    ///         IndustrialDemandSystem.industrialBuildingDemand / storageBuildingDemand / officeBuildingDemand (main-thread
    ///         copies of the last update)
    ///   V-42  Game.City.Tourism.m_CurrentTourists
    ///   V-06  Game.Objects.OutsideConnection, PrefabRef.m_Prefab -> OutsideConnectionData.m_Type, Game.Companies.StorageCompany
    ///   V-07  Game.Objects.ElectricityOutsideConnection / WaterPipeOutsideConnection left out
    ///   V-08  key = mode + Game.Objects.Transform.m_Position rounded to 10 m
    ///   V-10  Game.Prefabs.ResourceSystem.GetPrefabs()[resource] -> ResourceData (m_Price, m_Weight, m_Is* flags)
    ///         Game.City.CityConfigurationSystem.cityName (checked in the 1.7.0f1 decompile with V-13)
    /// </summary>
    internal static class CityReader
    {
        /// <summary>The query for the city's transport outside connections (V-06, V-07), made once by the reading system.</summary>
        public static EntityQueryDesc ConnectionQuery() => new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Game.Objects.OutsideConnection>(), ComponentType.ReadOnly<PrefabRef>(),
                          ComponentType.ReadOnly<Game.Objects.Transform>() },
            None = new[] { ComponentType.ReadOnly<Game.Objects.ElectricityOutsideConnection>(), ComponentType.ReadOnly<Game.Objects.WaterPipeOutsideConnection>(),
                           ComponentType.ReadOnly<Game.Common.Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
        };

        public static CityReading? Read(World world, EntityQuery connections)
        {
            var citySystem = world.GetExistingSystemManaged<CitySystem>();
            if (citySystem == null || citySystem.City == Entity.Null) return null;
            var city = citySystem.City;
            var em = world.EntityManager;
            var reading = new CityReading();

            var simulation = world.GetExistingSystemManaged<SimulationSystem>();
            reading.FrameIndex = simulation?.frameIndex ?? 0;
            reading.GameDays = reading.FrameIndex / (double)TimeSystem.kTicksPerDay;
            reading.CityName = world.GetExistingSystemManaged<CityConfigurationSystem>()?.cityName ?? "";

            if (em.HasComponent<Population>(city)) reading.Population = em.GetComponentData<Population>(city).m_Population;
            if (em.HasComponent<Tourism>(city)) reading.CurrentTourists = em.GetComponentData<Tourism>(city).m_CurrentTourists;

            var households = world.GetExistingSystemManaged<CountHouseholdDataSystem>();
            if (households != null)
            {
                reading.Education = new[] { households.UneducatedCount, households.PoorlyEducatedCount, households.EducatedCount,
                                            households.WellEducatedCount, households.HighlyEducatedCount };
                reading.Workable = households.WorkableCitizenCount;
                reading.CityWorkers = households.CityWorkerCount;
                reading.UnemploymentPercent = households.UnemploymentRate;
                reading.Students = households.StudentCount;
                reading.HouseholdsCounted = reading.Population == 0 || reading.Education[0] + reading.Education[1] + reading.Education[2]
                                            + reading.Education[3] + reading.Education[4] > 0;
            }

            var homes = world.GetExistingSystemManaged<CountResidentialPropertySystem>();
            if (homes != null)
            {
                var total = homes.TotalProperties; var free = homes.FreeProperties;
                reading.Homes = new[] { total.x, total.y, total.z };
                reading.FreeHomes = new[] { free.x, free.y, free.z };
            }

            var residential = world.GetExistingSystemManaged<ResidentialDemandSystem>();
            if (residential != null)
            {
                reading.ResidentialHouseholdDemand = residential.householdDemand;
                var b = residential.buildingDemand;
                reading.ResidentialBuildingDemand = new[] { b.x, b.y, b.z };
            }
            var commercial = world.GetExistingSystemManaged<CommercialDemandSystem>();
            if (commercial != null) reading.CommercialBuildingDemand = commercial.buildingDemand;
            var industrial = world.GetExistingSystemManaged<IndustrialDemandSystem>();
            if (industrial != null)
            {
                reading.IndustrialBuildingDemand = industrial.industrialBuildingDemand;
                reading.StorageBuildingDemand = industrial.storageBuildingDemand;
                reading.OfficeBuildingDemand = industrial.officeBuildingDemand;
            }

            ReadGoods(world, reading);
            ReadConnections(world, connections, reading);
            return reading;
        }

        /// <summary>
        /// V-06, V-07, V-08 (1.7.0f1): placed connections carry Game.Objects.OutsideConnection; the mode is the prefab's
        /// OutsideConnectionData.m_Type (OutsideConnectionTransferType flags); goods connections also have
        /// Game.Companies.StorageCompany; utility connections (ElectricityOutsideConnection, WaterPipeOutsideConnection)
        /// are left out by the query. The key is the mode and Game.Objects.Transform.m_Position rounded to 10 m.
        /// </summary>
        private static void ReadConnections(World world, EntityQuery query, CityReading reading)
        {
            var em = world.EntityManager;
            using (var entities = query.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in entities)
                {
                    var prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (prefab == Entity.Null || !em.HasComponent<OutsideConnectionData>(prefab)) continue;
                    var type = (int)em.GetComponentData<OutsideConnectionData>(prefab).m_Type;
                    var position = em.GetComponentData<Game.Objects.Transform>(e).m_Position;
                    var c = new ConnectionReading
                    {
                        TypeFlags = type, X = position.x, Z = position.z,
                        Goods = em.HasComponent<Game.Companies.StorageCompany>(e),
                    };
                    if ((type & 1) != 0) c.Modes.Add(TransportMode.Road);
                    if ((type & 2) != 0) c.Modes.Add(TransportMode.Rail);
                    if ((type & 0x10) != 0) c.Modes.Add(TransportMode.Ship);
                    if ((type & 4) != 0) c.Modes.Add(TransportMode.Air);
                    if (c.Modes.Count == 0) continue;
                    c.Key = c.Modes[0].ToString().ToLowerInvariant() + "@" + (int)Math.Round(position.x / 10) * 10 + "," + (int)Math.Round(position.z / 10) * 10;
                    reading.Connections.Add(c);
                }
            }
            reading.Connections.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            // Two connections of one mode within 10 m of each other would share a key: number the later ones.
            for (var i = 1; i < reading.Connections.Count; i++)
                if (reading.Connections[i].Key == reading.Connections[i - 1].Key || reading.Connections[i].Key.StartsWith(reading.Connections[i - 1].Key + "#"))
                    reading.Connections[i].Key = reading.Connections[i].Key.Split('#')[0] + "#" + (i + 1);
        }

        private static void ReadGoods(World world, CityReading reading)
        {
            var count = EconomyUtils.ResourceCount;
            var goods = new GoodReading[count];
            for (var i = 0; i < count; i++) goods[i] = new GoodReading { Resource = EconomyUtils.GetResource(i).ToString() };

            // V-10: each good's prefab (ResourceSystem.GetPrefabs()[resource]) carries ResourceData: the fixed price, weight
            // and flags. Prefab data, read on the main thread.
            var resources = world.GetExistingSystemManaged<ResourceSystem>();
            if (resources != null)
            {
                var prefabs = resources.GetPrefabs();
                var em = world.EntityManager;
                for (var i = 0; i < count; i++)
                {
                    var prefab = prefabs[EconomyUtils.GetResource(i)];
                    if (prefab == Entity.Null || !em.HasComponent<ResourceData>(prefab)) continue;
                    var d = em.GetComponentData<ResourceData>(prefab);
                    goods[i].Price = d.m_Price.x; goods[i].PriceY = d.m_Price.y; goods[i].Weight = d.m_Weight;
                    goods[i].Tradable = d.m_IsTradable; goods[i].Produceable = d.m_IsProduceable;
                    goods[i].Material = d.m_IsMaterial; goods[i].Leisure = d.m_IsLeisure;
                }
            }

            var statistics = world.GetExistingSystemManaged<CityProductionStatisticSystem>();
            if (statistics != null)
            {
                var consumptionProduction = statistics.GetConsumptionProductions();
                var usages = statistics.GetCityResourceUsages();
                for (var i = 0; i < count && i < consumptionProduction.Length; i++)
                {
                    goods[i].UsedByCompanies = consumptionProduction[i].x;
                    goods[i].Produced = consumptionProduction[i].y;
                }
                for (var i = 0; i < count && i < usages.Length; i++)
                {
                    var u = usages[i];
                    goods[i].UsedByHouseholds = u[CityProductionStatisticSystem.CityResourceUsage.Consumer.Citizens];
                    goods[i].UsedByServices = u[CityProductionStatisticSystem.CityResourceUsage.Consumer.ServiceUpkeep];
                    goods[i].UsedByIndustry = u[CityProductionStatisticSystem.CityResourceUsage.Consumer.Industrial];
                    goods[i].UsedByLevelUp = u[CityProductionStatisticSystem.CityResourceUsage.Consumer.LevelUp];
                    goods[i].ImportExport = u[CityProductionStatisticSystem.CityResourceUsage.Consumer.ImportExport];
                }
            }

            var companies = world.GetExistingSystemManaged<CountCompanyDataSystem>();
            if (companies != null)
            {
                var industrial = companies.GetIndustrialCompanyDatas(out var deps);
                deps.Complete();
                var shops = companies.GetCommercialCompanyDatas(out var shopDeps);
                shopDeps.Complete();
                for (var i = 0; i < count; i++)
                {
                    goods[i].ProducerCompanies = At(industrial.m_ProductionCompanies, i);
                    goods[i].ProductionWithCurrentWorkers = At(industrial.m_Production, i);
                    goods[i].CurrentWorkers = At(industrial.m_CurrentProductionWorkers, i);
                    goods[i].MaxWorkers = At(industrial.m_MaxProductionWorkers, i);
                    goods[i].ShopCompanies = At(shops.m_ServiceCompanies, i);
                }
            }

            foreach (var g in goods) if (g.Any) reading.Goods.Add(g);
            reading.Goods.Sort((a, b) => string.CompareOrdinal(a.Resource, b.Resource));
        }

        private static int At(Unity.Collections.NativeArray<int> array, int i) => array.IsCreated && i < array.Length ? array[i] : 0;
    }
}
