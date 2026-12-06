# Game hooks: what the mod needs from Cities: Skylines II

Every game type, method or behaviour the mod relies on has a row here. Rows started as **leads** from a community
decompile of v1.6.2f1 (research log, now in [archive/](archive/)). In plan step 10 (2026-12-05) every row was checked
against the code of the **installed** game, which by then was **1.7.0f1**. A row still needs one queued test on a
disposable copy of a save before an effect is switched on (plan steps 11-13).

- Code may use a hook only once its row says `verified`, with the build and the evidence. Cite the `V-xx` in a code comment.
- If a hook cannot be verified, the feature only shows information and changes nothing ([PLAN.md](PLAN.md) "Game checks").
- Status values: `open` · `partly verified (what is confirmed; what still needs a runtime check)` · `verified (build, date, evidence)` · `false (what is actually true)`.
- "Verified (code)" means read in the decompiled game code; it still needs its runtime check, listed in the row.
- Rows the simplified plan no longer needs (V-09, V-19, V-20, V-22, V-25 to V-28, V-30 to V-32) are in [archive/ASSUMPTIONS.md](archive/ASSUMPTIONS.md).

## Installed environment (re-checked 2026-12-05)

| Item | Value | Source |
|---|---|---|
| Game | **1.7.0f1 (1452.d68f) [6384.36357]**, Steam build id 26983845. `Game.dll` dated 2026-12-02, SHA-256 `7E90CBAFECCCA140F70E91FD7F57C5C4BDA5C1A7797187EB01BC05F6593B2760`. **The game updated since 2026-11-06 (was 1.6.2f1).** | `Player.log` "Game version", `appmanifest_949230.acf` |
| Unity engine | 2022.3.71f1 | `Player.log` |
| Modding toolchain | Installed. `Mod.props`: `TargetFramework net48`, `LangVersion 9.0`. Entities 1.3.10 source generators present. .NET Framework 4.8 reference assemblies present. | `%CSII_TOOLPATH%` |
| Toolchain Unity project | 2022.3.62f2, older than the engine. Probably harmless for code-only mods; update it from the game's Options > Modding if a build or post-process fails. | `UnityModsProject/ProjectSettings/ProjectVersion.txt` |
| Paths | Managed DLLs: `…\steamapps\common\Cities Skylines II\Cities2_Data\Managed`. User data: `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II`. Local mods: `<user data>\Mods`. | `CSII_*` user environment variables |
| How the code was read | `ilspycmd` 8.2 (already on this PC under `%LOCALAPPDATA%\Temp\cs2rsg\tools`, not installed by this project) decompiled the installed `Game.dll` into a private scratch folder, read-only. One debug method failed to decompile (`DebugSystem.BuildRenderingDebugUI`, irrelevant). | step 10 |
| Mods active in the last session | Many, including Harmony-based ones, Move It, and mods that change statistics profiles (RWH, Time2Work and others under `ModsData/`). | `Logs/Modding.log`, `ModsData/` |

**Consequence for in-game tests:** use a playset with only this mod enabled, or record every active mod in `testlogs/`.

## What the game code says about the simulator's assumptions

These contradict or narrow what the simulator (steps 4-9e) assumes. Each is from the 1.7.0f1 code.

1. **Prices are fixed and global.** `ResourceData.m_Price` (x = industrial price, y = shop mark-up) is set once from the
   prefab (`ResourceSystem`, `m_InitialPrice`) and nothing in the simulation changes it. All trade *inside* a city is at
   these prices. The only city-local, per-good price term is the outside connection's import cost (V-17).
2. **Imports get dearer the more a city imports.** The stand-in's "imports cost the same however much you import" is
   false: `TradeSystem.CalculateTradeCost` multiplies the per-unit import cost by `1 + distanceCost × max(50, √(−balance))`
   when the city is a net importer of that good (balance decays 1% per tick, 128 ticks a day). It is per good and
   per mode for the whole city, not per connection.
3. **The world always buys exports, at the fixed price, with no freight taken off.** A delivery truck that reaches an
   outside connection pays the exporter `amount × m_Price.x` (V-36, V-40). The simulator's "world price minus freight"
   is not what the game does; there is **no city-local export price** to set.
4. **Industry grows only for local demand.** `IndustrialDemandSystem` sets demand per good from what the city's own
   companies need as inputs (plus service upkeep, plus households for office goods) against local production. Export
   opportunities do not raise demand. Extractors spawn whenever there is a free extractor lot, regardless of demand.
5. **Office goods trade with the world without trucks.** Weightless goods (Software, Telecom, Financial, Media) are
   bought from and sold to outside connections with no path, no stock limit and no traffic (V-41). This matches step 9d.
6. **Commuters and tourists pick a connection by type, not by gate.** Spawners use one weight per mode
   (`DemandParameterData.m_CommuterOCSpawnParameters`, `m_TouristOCSpawnParameters`); there is no per-gate rate (V-24).
7. **The game reports household use of goods separately; factory and shop use come together** as production-chain
   inputs (V-11, V-39).

## Setup

| ID | Needed for | Assumption | Status |
|---|---|---|---|
| V-01 | everything | The installed CS2 build matches the build the hooks were checked on | **verified** (1.7.0f1 (1452.d68f), 2026-12-05). The 1.6.2f1 research baseline is out of date; every row below was re-read in 1.7.0f1. Steam can update the game at any time: compare the `Game.dll` SHA-256 above before every queued test, and re-read the rows if it changed. |
| V-02 | the mod can use the engine library | Mods built with the official toolchain target .NET Framework 4.8 / Unity Mono and can reference a `netstandard2.0` library DLL shipped beside the mod | **partly verified** (1.7.0f1, 2026-12-05). The toolchain targets `net48`; `Managed/` still has the `netstandard.dll` 2.1.0.0 facade. Not yet seen at runtime. **Runtime check (step 11):** the skeleton mod ships `Regions.Contracts.dll` and logs a Contracts type. **Runtime (step 11, 2026-12-06, queue 20261206-115745-7976): verified.** `[V-02] PASS`: Regions.Contracts 1.0.0 loads beside the mod on 1.7.0f1. |
| V-03 | the mod reads and writes region files | A JSON serializer is safely loadable in-game without version conflicts with other mods | **partly verified** (1.7.0f1, 2026-12-05). The game still ships **Newtonsoft.Json 13.0.2** in `Managed/`; reference it with `Private=false` and ship no copy. Newtonsoft writes `100.0` and CRLF on Windows; the exporter must write LF (Contracts rule 1). **Runtime check (step 11):** round-trip a `CitySnapshot`. **Runtime (step 11): verified.** `[V-03] PASS`: Newtonsoft 13.0.0.0 (the game's) writes and reads back a CitySnapshot; the mod's city file was read by `RegionJson` and accepted by `RegionFolder.WriteCity`, byte for byte the same. |
| V-04 | the region folder | A writable per-user folder exists for region files and normal file IO works there | **partly verified** (1.7.0f1). `Colossal.PSI.Environment.EnvPath.kUserDataPath` is still the user data folder (used by `Game.Modding.Toolchain`). Proposed root: `ModsData/Regions/<regionId>/`. **Runtime check (step 11):** write, rename and read back a file. **Runtime (step 11): verified.** Files created and atomically replaced under `ModsData/Regions/` (`_spike`, `_readings`). |
| V-05 | load and save signals | `IMod.OnLoad(UpdateSystem)` / `OnDispose()`; systems registered in a chosen phase; a "city loaded" and "save completed" signal | **verified (signatures)** (1.7.0f1, 2026-12-05). `Game.Modding.IMod` is unchanged. `UpdateSystem.UpdateAt/UpdateBefore/UpdateAfter<T>(phase)` and `<T, TOther>(phase)` exist. `GameManager.onGameLoadingComplete` and `onGameSaveLoad(saveName, preview, start, success)` exist; `Save` raises `start: true` before writing. **Runtime check (step 11):** whether `onGameSaveLoad` also fires on load. **Runtime (step 11): verified.** `onGameSaveLoad` fires only for saves (start=True before writing, start=False/success after, 4-6 s apart), never for loads; `OnGamePreload` and `OnGameLoadingComplete` fire on each load; a system registered with `UpdateAt(UIUpdate)` runs. |
| V-18 | which game systems can be patched | Which relevant systems are Burst-compiled, and so not Harmony-patchable | **verified (code)** (1.7.0f1). Every job used below is `[BurstCompile]` (TradeSystem, ResourceBuyerSystem, ResourceExporterSystem, demand and spawn systems, move-away systems). Their managed `OnUpdate` could be patched, but **no hook below needs Harmony**: they use ECS data, the game's own components, public getters and `ComponentSystemBase.Enabled`. |
| V-29 | tools used to read the game code | Third-party tooling is safe to run | open. Nothing was installed for this project. Step 10 used the `ilspycmd` already on the PC to read the installed `Game.dll` (read-only) into a private scratch folder. The ILSpy and "cities2" MCP servers remain unreviewed. Rule: read-only decompilation only; nothing that drives the game or writes into the game, `Mods/` or a save. |

## Reading a city (plan steps 4-5, 9b-9e)

| ID | Needed for | Status |
|---|---|---|
| V-06 | which outside connections a city has | **verified (code)** (1.7.0f1). Placed connections carry the tag `Game.Objects.OutsideConnection`; mode is `Game.Prefabs.OutsideConnectionData.m_Type` on the prefab (via `PrefabRef`), flags `OutsideConnectionTransferType { None 0, Road 1, Train 2, Air 4, Ship 0x10, Last 0x20, All 0x17 }`. Goods connections also have `Game.Companies.StorageCompany`, a `Resources` buffer and a `TradeCost` buffer (the query `TradeSystem` uses). Runtime: list them on a test map. **Runtime (step 12, 2026-12-06, queue 20261206-123756-958): read.** Pittman Center: 24 road, 5 rail, 1 ship, 30 air connections; Cheltenham: 11 road, 3 rail, 4 air. Each highway appears as two connections (one per direction, about 20-30 m apart), and air routes as many map-edge connections. All carried `StorageCompany` (goods). |
| V-07 | telling utility connections apart | **verified (code)** (1.7.0f1). Utility connections carry `Game.Objects.ElectricityOutsideConnection` or `WaterPipeOutsideConnection`; the game's own people queries exclude both (and `Building`). |
| V-08 | stable connection keys across saves | **partly verified** (1.7.0f1). Each connection has a `Game.Objects.Transform` and a mode, so a key of mode + rounded position is possible. Runtime: same key after save/reload and after nearby road edits. **Step 12:** keys are the mode and the position rounded to 10 m (`road@7180,1380`); the two directions of a highway get different keys. Same key after a save and reload: to be confirmed by comparing the step 12 rounds' readings. |
| V-10 | names of goods | **verified (code)** (1.7.0f1). `Game.Economy.Resource` is a `[Flags] ulong` enum: Money, then 40 resources from Grain to Fish (goods, plus Lodging, the three mail kinds and Garbage; Steel = `1<<26`), Last = `1<<41`; `EconomyUtils.ResourceCount` = index of Last. Per good on the prefab: `ResourceData { float2 m_Price; float m_Weight; bool m_IsProduceable, m_IsMaterial, m_IsTradable }`. `m_Weight == 0` = office (immaterial) goods; `EconomyUtils.IsOfficeResource` = Software, Telecom, Financial, Media. Amounts are whole units. **Runtime (step 12): read** for 35 of 36 goods (Steel 20, Software 40 and weightless; shop goods such as Meals not tradable). |
| V-11 | production and use per good | **partly verified** (1.7.0f1). `CityProductionStatisticSystem` (32 updates a day, smoothed): `GetConsumptionProductions()` → per good `int2` (x = companies' input use, factories and shops together; y = production); `GetProductionChains()` → per (input 1, input 2, output) chain; `GetCityResourceUsages(Consumer, Resource)`. Only these use categories are written: `ServiceUpkeep`, `Citizens` (household purchases, leisure, lodging), `ImportExport` (net trade), `Industrial` (office goods used by industry only), `LevelUp`. `Retail`, `Commercial`, `Office`, `Heating` are never written (always 0). Runtime: values against a hand count, and reading only after the system's job (`AddCityResourceUsageReader`). **Units (code, 1.7.0f1):** per game day: `CityResourceUsage.GetNextStepValue` stores kUpdatesPerDay (32) x the lerped per-update amount. `GetConsumptionProductions()` and `GetCityResourceUsages()` return copies made on the main thread in `OnUpdate` (and on load), safe to read on the main thread. **Runtime (step 11):** read on Pittman Center (36 goods); production matches what companies can make with their workers within a few percent. Right after a load the figures still move as the game recounts. |
| V-39 | use of a good split between factories and shops/households | **partly verified** (1.7.0f1). Households: `Consumer.Citizens` per good. Factories and shops both appear as inputs in `GetProductionChains()`; split them by matching each chain to its company prefab's `IndustrialProcessData` (shops have `ServiceCompanyData`). Office goods used by industry: `Consumer.Industrial`. So the split is possible but derived, not reported. Runtime: check the chain matching on a test city. |
| V-12 | how long to measure | **verified (code)** (1.7.0f1). A day is 262,144 frames (`TimeSystem.kTicksPerDay`). Companies: `EconomyUtils.kCompanyUpdatesPerDay = 256`, each company in one of 16 update frames, so each runs 16 times a day. `TradeSystem` 128 a day; `CityProductionStatisticSystem` 32 a day, lerp-smoothed; demand systems every 16 frames. Read the smoothed figures once a day. |
| V-13 | company counts, population, jobs | **verified (code)** (1.7.0f1). `CountCompanyDataSystem.GetIndustrialCompanyDatas(out deps)` → per good `m_ProductionCompanies`, `m_Production`, `m_Current/MaxProductionWorkers`, `m_Demand`, `m_ProductionPropertyless`; `GetCommercialCompanyDatas(out deps)` → `m_ServiceCompanies`, workers, `m_ServicePropertyless`. Population: city entity `Game.City.Population.m_Population`; `CountHouseholdDataSystem` properties (`MovedInCitizenCount`, `UneducatedCount` … `WellEducatedCount`, `CommuterHouseholdCount`, `TouristCitizenCount`, `GetEmployables`); `CountWorkplacesSystem.GetFreeWorkplaces()`. Runtime: values and cost. **Runtime (step 11): read** (population 408,666, education, workers, homes, companies per good). The household counter (`CountHouseholdDataSystem`) returns an empty count on its first update after a load (education and workers 0): the mod treats that as not counted yet, never as zero. Its properties, and `CountResidentialPropertySystem`'s, are main-thread copies of the last count; `GetIndustrialCompanyDatas(out deps)` needs `deps.Complete()` before reading on the main thread. |
| V-14 | reading changes nothing in the game | open (runtime only). Plan: read only through the getters above, once a day, completing the returned `JobHandle` first and never writing. Runtime: the step 11 test compares a city with and without the mod. **Step 11:** by construction (getters and main-thread copies only, nothing scheduled or written) and a normal run with no errors; a with/without comparison is not possible (the simulation is not deterministic between runs). |
| V-15 | what the mod keeps in a save | open (runtime only). The game's own systems use `ISerializable` + `IDefaultSerializable` (e.g. `TradeSystem`). The plan keeps region state in the region folder, so the mod may need nothing in the save. Runtime: a save still loads after the mod is removed. |
| V-16 | checking a test save is untouched | open. Done by the test harness outside the game (checksums in `testlogs/`), not by a game hook. **Step 11: done** by checksums outside the game (`testlogs/2026-12-06-step11-read.md`): the source save is unchanged after the rounds. |
| V-37 | zoned land, and zoned land not built on, per zone type | **partly verified** (1.7.0f1). Zoning lives on `Game.Zones.Block` entities: buffer `Cell { CellFlags m_State; ZoneType m_Zone; short m_Height }` (flags include `Blocked`, `Visible`, `Occupied`) and buffer `VacantLot { int4 m_Area; ZoneType m_Type; short m_Height; LotFlags m_Flags }`, the zoned empty lots `ZoneSpawnSystem` builds into. Zone kind: `ZoneSystem.GetPrefab(zoneType)` → `ZoneData { AreaType m_AreaType (Residential, Commercial, Industrial); ZoneFlags m_ZoneFlags }`, office = `ZoneData.IsOffice()`. Read: count visible, unblocked cells per kind (zoned) and `Occupied` cells (built); vacant = the rest, or the `VacantLot` areas. Built homes: `CountResidentialPropertySystem` (`m_FreeProperties`, `m_TotalProperties` per density). Runtime: what the flags mean on a test map; cost of walking all blocks (once a day). |
| V-38 | the game's demand per zone | **verified (code)** (1.7.0f1). `ResidentialDemandSystem.householdDemand`, `.buildingDemand` (int3: low, medium, high); `CommercialDemandSystem.companyDemand`, `.buildingDemand`, `GetResourceDemands(out deps)`; `IndustrialDemandSystem.industrialCompanyDemand`, `.industrialBuildingDemand`, `.officeCompanyDemand`, `.officeBuildingDemand`, `.storageCompany/BuildingDemand`, `GetResourceDemands(out deps)` (0-100 per good, offices included); factor arrays (`GetIndustrialDemandFactors`, `GetOfficeDemandFactors`, `GetDemandFactors`, `Get…DensityDemandFactors`). The on-screen bars (`CityInfoUISystem`) smooth residential `buildingDemand.x/y/z`, commercial `buildingDemand`, `max(industrialBuildingDemand, storageBuildingDemand)` and `officeBuildingDemand`. Read only. **Runtime (step 11): read** (Pittman Center: R 100/100/100, C 100, I 72, storage 0, O 0). |

## Trade, people and visitors through outside connections

| ID | Needed for | Status |
|---|---|---|
| V-40 | the world always buys exports | **partly verified** (1.7.0f1). Yes, for goods the connection's prefab stores (`StorageCompanyData.m_StoredResources`) and that can reach it by road or cargo line. As an export target a connection skips the free-space check (`ResourcePathfindSetup.SetupResourceExportJob`), and `TradeSystem` drains its stock toward half its `StorageLimitData` limit every tick. Factories export output whenever a cheap truck load exists (`ProcessingCompanySystem`), extractors above 3/4 storage (`ExtractorCompanySystem`), offices above 2/3 of virtual storage (`OfficeAISystem`). Warehouses with free space compete as targets. Paid at the fixed price with no freight off (see V-36). Runtime: which goods each connection prefab stores. |
| V-41 | office goods traded with the world | **verified (code)** (1.7.0f1). Weightless goods: a connection sells any amount without stock (`ResourcePathfindSetup`), and an export goes to a random goods connection with no path or truck (`ResourceExporterSystem.HandleExportsJob`). `TradeSystem` keeps their stock at 0. Industry also uses office goods in proportion to its output (`ProcessingCompanySystem` → `OfficeAISystem`, paid at `m_Price.x`). |
| V-42 | residents' leisure trips and tourists | **verified (code), read only** (1.7.0f1). Residents: `LeisureType.Travel` sends a citizen to an outside connection, which `LeisureSystem` treats as a leisure place (efficiency 20, no goods, no spending). Tourists: `TouristSpawnSystem` spawns `TouristHousehold` households at a connection picked by mode weight (`m_TouristOCSpawnParameters`), with a city-wide chance from `TourismSystem.GetTouristProbability(attractiveness, current tourists, weather)`; they spend in the city's shops and lodging and leave via `TouristLeaveSystem`. Read: `Game.City.Tourism { m_CurrentTourists, m_AverageTourists, m_Attractiveness, int2 m_Lodging }`, `StatisticType.TouristCount/TouristIncome`. Nothing per gate; the mod only reads and estimates (step 9e). **Step 9e use (simulator, 2026-12-06):** `IGameCity.ReadFigures` reports `CitySnapshot.visits` (residents on day trips and overnight stays out, tourists in, their spending), labelled as estimates; the mod credits the trips out to the closed cities in reach and never sets visitors (`IGameCity` has no member for it). In-game reading still to do (step 11): tourists from `Tourism.m_CurrentTourists`; residents away from citizens whose leisure target is an outside connection (`LeisureType.Travel`), counting method to confirm at runtime; day trips and overnight stays are not told apart by the game, so the split is the mod's estimate (`visits.dayTripShare : overnightShare`). |
| V-23 | completed household moves | **verified (code)** (1.7.0f1). Move-in completes when a member reaches the household's rented home: `CitizenTravelPurposeSystem` sets `HouseholdFlags.MovedIn` and adds `StatisticType.CitizensMovedIn`. Move-out completes when every member has `CitizenFlags.MovingAwayReachOC`: `HouseholdMoveAwaySystem` adds `Deleted` and, for moved-in households, `CitizensMovedAway` and `MovedAwayReason`. The `MovingAway` component alone is not completion. Read via `CityStatisticsSystem.GetStatisticValue(type)` or `CountHouseholdDataSystem.MovingInCitizenCount / MovingAwayHouseholdCount`. |

## Effects (plan step 13)

### V-17 Import prices: what one city pays for imports — **partly verified** (1.7.0f1, 2026-12-05)

- **Code:** an import costs the buyer `amount × (ResourceData.m_Price.x + seller connection's TradeCost.m_BuyCost)`
  (`ResourceBuyerSystem` sales job, `EconomyUtils.GetIndustrialPrice`, `GetTradeCost`). `TradeCost` is a buffer per
  connection entity, one entry per good. `TradeSystem` (128 a day) rewrites it from `CalculateTradeCost` (weight ×
  mode cost × the import multiplier in note 2 above, then the city-wide `CityModifierType.ImportCost` policy).
  Between ticks `ResourceExporterSystem` and `StorageTransferSystem` nudge it toward recent truck costs. Buyers choose
  sellers with `m_BuyCost × amount × 0.01` added to the connection's path cost, so a dearer connection loses buyers to
  local sellers.
- **City-local and per good:** yes. The connections belong to the loaded city only; no global price is touched.
- **How:** a mod system `UpdateAfter<RegionImportCostSystem, TradeSystem>(GameSimulation)` that, after each
  `TradeSystem` tick, reads `m_BuyCost` (the game's own cost: `DefaultImportPrice = m_Price.x + m_BuyCost`) and writes
  `m_BuyCost = max(0, regionPrice − m_Price.x)`, capped by `maxPriceChange`, in a job over `{StorageCompany,
  OutsideConnection, TradeCost}` excluding `Deleted`/`Temp`. No Harmony.
- **Limits:** cannot go below `m_Price.x` (a negative cost would give negative path costs). One value per good for all
  of the city's connections. `CityModifierType.ImportCost` is all goods at once, so it is not used. Never edit
  `ResourceData.m_Price` (global, and it also prices trade inside the city).
- **Risks:** a buyer whose own `TradeCost.m_BuyCost` goes above 5 gets the game's "expensive input" flag
  (`BuyingCompanySystem.kNotificationCostLimit`); weightless exports pay `amount × m_BuyCost` of the connection on top,
  so raising an **office** good's import cost also raises its export income (skip office goods, or accept it);
  `TradeCost` is saved, but `TradeSystem` rewrites it on its next tick, so removing the mod is safe; mods that
  replace `ResourceBuyerSystem` or `TradeSystem` (e.g. RealEco) conflict.
- **Runtime check (step 13):** the written cost holds between ticks; buyers' paid price moves; no runaway
  notifications; mod off returns the game's value within one tick.

### V-36 Export prices: what one city's exports sell for — **false** (1.7.0f1, 2026-12-05)

- **What is true:** a weighted export earns `amount × ResourceData.m_Price.x` when the delivery truck reaches the
  connection (`DeliveryTruckAISystem`, an `Exporting` trip, not a storage transfer). No freight is taken off and no
  connection-local term is used. The connection's `TradeCost.m_SellCost` and `CityModifierType.ExportCost` only change
  where trucks go (`ResourcePathfindSetup.SetupResourceExportJob`), not the money. Office exports earn
  `m_Price.x + the connection's m_BuyCost` per unit (normally 0).
- **Consequence:** no safe city-local export price exists. Changing it would need the global prefab price (ruled
  out) or writing company money (no verified hook). **The export price is information only**; `SetExportPrice` stays
  a no-op in the game, and the panel shows the region's export price as an estimate.

### V-21 Raised demand for an industry — **partly verified** (1.7.0f1, 2026-12-05)

- **Code:** `IndustrialSpawnSystem` (every 16 frames, when `frameIndex / 16 % 8 == 2` and the game's total
  industrial + storage + office company demand is above 0) spawns a company of good r when
  `random(5000 / clamp(log10(1 + population), 1, 5)) < demand[r]` and no company of r is waiting for a building.
  `demand` is `IndustrialDemandSystem.GetResourceDemands(out deps)` (0-100 per good). The company then rents a free
  building; if there is none, it counts as propertyless, which raises that good's building demand, and
  `ZoneSpawnSystem` builds, but only while the game's own total `industrialBuildingDemand` is above 0.
  `CommercialSpawnSystem` works the same way for shops (`CommercialDemandSystem.GetResourceDemands`, gated on the
  game's `companyDemand > 0`).
- **How:** a mod system `UpdateAfter<RaiseDemandSystem, IndustrialDemandSystem>(GameSimulation)` completes `deps` and
  writes `demand[r] = max(game value, target)` for the catch-up days (41 ints, main thread). The demand bars are not
  touched (they read the totals). No Harmony.
- **Limits:** this fills empty zoned buildings (exactly what catch-up leaves behind); new buildings appear only when
  the game itself wants industrial buildings; if the game's total company demand is 0 the spawner does not run at all;
  extractors spawn whenever an extractor lot is free, without demand.
- **Risks:** the array is rewritten every 16 frames, so the mod must write again each time; demand-replacing mods
  conflict. **Runtime check (step 13):** a raised good gets new companies in empty buildings within a day; the bar does
  not change.

### V-33 Immigration limit — **partly verified** (1.7.0f1, 2026-12-05)

- **Code:** `HouseholdSpawnSystem` (every 16 frames) spawns households at a random outside connection whenever
  `ResidentialDemandSystem.householdDemand > 0`; there is no cap or rate setting. New households then look for a home
  (`HouseholdFindPropertySystem`) and leave if they find none.
- **How:** count arrivals during the day (new households without `MovedIn`, or `CountHouseholdDataSystem`
  `MovingInCitizenCount`), and set `World.GetExistingSystemManaged<HouseholdSpawnSystem>().Enabled = false` once the
  day's allowance is used; enable it again the next day, on unload and when the effect is switched off. No Harmony,
  city-local.
- **Risks:** households already on their way still arrive (the cap overshoots by a few hours of arrivals); the demand
  bar keeps showing demand (not faked, just unmet); `Enabled` is not saved, so the mod must restore it; a mod that
  replaces or disables the same system conflicts.
- **Runtime check (step 13):** arrivals stop within a day of the cap; nothing else in the city changes.

### V-24 Commuters at an outside connection — **partly verified** (1.7.0f1, 2026-12-05)

- **Code, inbound:** `CommuterSpawnSystem` (every 16 frames, while commuters × `m_CommuterWorkerRatioLimit` < workers)
  spawns `(free jobs − employable people, education 2-4) / m_CommuterSlowSpawnFactor` households with
  `HouseholdFlags.Commuter` and `CommuterHousehold { m_OriginalFrom = connection }`, at a connection chosen by mode
  weight, not per gate. The prefab field `OutsideConnection.m_Commuting` is still unused.
- **Code, outbound:** connections have workplaces; a resident's `Worker.m_Workplace` can be a connection
  (`CitizenPathfindSetup` adds an 8000 penalty; `WorkerSystem`).
- **Reading per gate:** verified (code): count `CommuterHousehold` by `m_OriginalFrom`, and workers whose workplace
  is a given connection.
- **Changing:** limit inbound by switching `CommuterSpawnSystem.Enabled` (as V-33). Add inbound at a chosen gate by
  creating households exactly as `SpawnCommuterHouseholdJob` does (household prefab archetype, `PrefabRef`,
  `Household { Commuter }`, `CommuterHousehold`, `CurrentBuilding = connection`). No hook to add outbound commuters:
  read only.
- **Risks:** created commuters are people from nowhere unless they match a closed city's workers (the mod's ledger
  must count them); they only stay if jobs are free. **Runtime check (step 13):** created commuters find jobs, travel
  through the chosen gate and leave cleanly.

### V-34 Companies leave, buildings kept — **verified (code)** (1.7.0f1, 2026-12-05)

- **Code:** the game's own path is to add `Game.Agents.MovingAway` (default) to a company. `CompanyMoveAwaySystem`'s
  `MovingAwayJob` (query: `ProcessingCompany` + `MovingAway` + `PropertyRenter`) puts the building on the market
  (`PropertyToBeOnMarket`, unless abandoned), raises `RentersUpdated`, removes the workplace notifications and adds
  `Deleted` to the **company** only. The building stays.
- **How:** an `EndFrameBarrier` command buffer adds `MovingAway` to N companies of an industry (chosen by
  `PrefabRef` → `IndustrialProcessData.m_Output.m_Resource`, excluding `MovingAway`, `Deleted`, `Temp`). Other mods see
  an ordinary move-away.
- **Runtime check (step 13):** workers are released; the building is for rent; whether extractor companies also carry
  `ProcessingCompany` (prefab data, not in code).

### V-35 Households move out, homes kept — **verified (code)** (1.7.0f1, 2026-12-05)

- **Code:** `CitizenUtils.HouseholdMoveAway(EntityCommandBuffer, household, MoveAwayReason)` adds
  `MovingAway { m_Reason }`, the same call the game uses for unhappy or broke households. `HouseholdMoveAwaySystem`
  then removes members' `Worker`, picks a connection (road if the household owns a car), and deletes the household when
  everyone has left (V-23). The home stays and its renters are updated.
- **How:** pick moved-in households with a `PropertyRenter`, not `TouristHousehold`, `CommuterHousehold` or
  `MovingAway`, grouped by members' education; cap per day. `MoveAwayReason` has no "mod" value: use `NotHappy` or
  `NoSuitableProperty`, which shows in the game's move-away statistics.
- **Runtime check (step 13):** the count that left matches; homes become free; no homeless households are created.
