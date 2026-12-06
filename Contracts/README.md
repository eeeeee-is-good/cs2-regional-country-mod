# Contracts: the region's data

Plain C# classes for what is saved in a region folder, and what a price quote looks like. No schemas: the classes
are the definition. Every saved file carries `version` (now 2, see `DataVersion`); bump it when an old file can no
longer be read as it is.

| Class | File | Written by | Read by |
|---|---|---|---|
| `RegionManifest` | `region.json` | you (later the region UI) | engine, mod (to find its city id) |
| `ModelParameters` (in `region.json`, as `parameters`) | | you, or the sandbox's settings editor | engine, simulator |
| `CitySnapshot` | `cities/<cityId>.json` | the mod when a city is saved, or the simulator | engine |
| `QuoteResult` | not saved | engine | sandbox, tests, later the in-game panel |

The applied prices (`SignalState`, `signals.json`) are defined in the engine. See [RegionStore/README.md](../RegionStore/README.md) for the folder.

## Settings

Every number of the model is in `ModelParameters` (`Settings.cs`), with defaults in `RegionDefaults.cs`. None is a
game constant, and none is fixed in the code.

| Setting | What it holds |
|---|---|
| `goods` | Each good: id, name, producer price, world price, export price, the transport modes it can use, households' price sensitivity, stage (raw, part, finished, service), household use per person; `weightless` (office services: no freight, no traffic, any mode), `local` (the shops' services: never traded), `retailShare` (shops' work selling finished goods, counted as use of the shops' good) |
| `industries` | Each industry: the good it makes, capacity per company, jobs per unit made by people group, goods used up per unit (supply chains), and the `zone` its companies need: extraction, industrial (the default), commercial or office |
| `peopleGroups` | Each group: id, name, population in a city that reports none |
| `modeCosts` | Freight per link by mode: fixed cost + cost per km |
| `importTariffs` | Customs on world goods, at most one per good |
| `scarcity` | The supply curve's slope and cap; null = off |
| `prices` | How fast applied prices move (`maxStepFraction`) |
| `economy` | How output, household use and companies react per period; zoned land at the start (`initialSpaceRatio`, `initialExtractionLandRatio`); shops a city gets at the start (`initialShopUtilisation`) |
| `people` | Local jobs (city services per home: `serviceJobsPerHome`; other local jobs), homes and land zoned for homes, commuting, migration, arrivals from and departures abroad per period |
| `visits` | Step 9e, simulator only: the good visitors spend on (`good`, default the shops' services; empty or null = no visiting), day trips and overnight stays per resident, the longest trip and how pull falls with distance, what each visitor and tourist spends, tourists from abroad per unit of shop capacity, and the room a visitor takes on a link |

Goods, industries and groups are lists: add or remove them by editing the list. Ids must be unique. Industries refer
to goods by id; jobs tables refer to groups by id. The engine checks what it uses (`RegionStateValidator`); the
simulator checks the rest (`SettingsCheck`), and both report problems in words.

## Rules

1. **null means unknown, never zero.** `0` is a measured zero. A city whose output or local use is unknown does not sell.
2. Files are UTF-8 without BOM, LF line endings, camelCase names, enums as names, explicit nulls. Unknown properties are rejected so typos show up (`RegionJson` in RegionStore).
3. A city's `seq` starts at 1 and goes up by one each time it publishes. The region folder only accepts a newer `seq`, so loading an older save never overwrites newer figures.
4. `endpointKey` identifies an outside connection within its city, stable across saves (V-08). It is never an ECS entity index.
5. `cityId` comes from `region.json`. Until save identity is verified (V-15), the mod finds its id by matching `saveRef`.

## How a price is worked out

See `RegionalEngine/src/LandedCostEngine.cs`.

- **Offers:** one per other city that reports the good; one per world connection of the destination; and one per other city's world connection the destination can reach (world goods come in through that port and travel on inland).
- **City offer:** producer price + scarcity premium + freight + congestion along the cheapest usable route. No customs between cities.
- **World offer:** world price + freight to the port + congestion at its world connection (+ freight and congestion inland, through another city's port) + the import tariff (`worldPrice × adValoremPercent / 100 + specificPerUnit`).
- **Congestion** (when `parameters.congestion` is set; `Traffic.cs`): every link and world connection has a capacity per day (the link's own, or its mode's). Freight on it is multiplied by `min(maxMultiplier, 1 + alpha × (flow / capacity) ^ power)`: about the same when quiet, 15% dearer at capacity by default, steeply dearer beyond, never above the ceiling. Flows are all goods together. The engine works out flows and prices together: each round every city with a shortage buys from its cheapest offer at the current freight, the goods go on the links of the route, and freight is recalculated; rounds are averaged until flows settle, so a city may buy from more than one place. Solved once per region state and shared by every quote on it.
- **Freight per link:** `fixedCost + costPerKm × distanceKm`. A link is usable when it is not broken, its mode has a cost, the good can travel by that mode, and both ends are transport connections that list the mode. Utility connections never carry goods.
- **Weightless goods** (`weightless`, step 9d: office services; CS2 1.7.0f1 V-41): nothing physical moves. A city's offer costs its producer price (plus any scarcity premium) and a world offer the world price plus the tariff: no freight, no congestion, no path, any mode (the good's modes are ignored), and nothing is put on a link or world connection. A route of usable links is still needed between two cities (or to a world connection). What a city buys of it from the region is counted as sold by every seller it can reach, in proportion to their spare (they all cost the same).
- **Local goods** (`local`, step 9d: the shops' services): sold only where they are made. No offers, no flows, no scarcity market, no export, no buying or selling price.
- **Spare to sell:** `output − local use`, capped by capacity when capacity is known (`SupplyRule.cs`).
- **Demand:** `local use − output` when both are known (`DemandRule`).
- **Scarcity pricing** (when `parameters.scarcity` is set; `ScarcityEvaluator.cs`):
  - Each supplier is a small market at its gate. Its supply curve is flat at the producer price up to its spare, then rises: `base × (1 + min(maxPremium, premiumSlope × (q / spare − 1)))`.
  - Each city with a deficit that can reach the supplier leans on it while it is no dearer than its next-best option (another supplier, or the world). The cleared price is the lowest price where supply covers that demand, so the world price acts as a ceiling.
  - Competing suppliers are cleared together until nothing changes. This is deterministic.
  - A city leans on one supplier at a time; its demand is not split.
- **Choice:** the cheapest eligible offer; a tie goes to the earlier offer (city offers by id, then world offers by key).
- **Exclusions,** first reason that applies: `UnknownResource`, then `NoPath` or `ModeIncompatible`, then `UnknownSupply`, then `NoSupply`.

- **Selling price** (applied prices, `SignalPlanner`): a producing city sells at the producer price, or its scarcity price when cities want more than its spare. When part of its surplus finds no buyer in the region and the city can reach a world connection, the world buys it at the good's fixed export price (`exportPrice`, default the producer price; no freight taken off, as in CS2 1.7.0f1, `WorldExportPrice`). The selling price is then the average over its output: the region's part at its gate price, the exported rest at the export price.
- **What a producer makes** (simulator and the mod's closed cities): it follows its margin, the selling price minus what its inputs cost, so a dearer input cuts output down the chain. What a city makes of an input itself costs its own price and the rest what bringing it in costs (`GoodsDynamics.MixedPrice`). A city that can reach no world connection makes only what its own city uses and the region buys, plus `economy.salesHeadroom`. An input no offer can bring in limits output to what the city makes of it itself; with several such inputs, the scarcest one limits it.
- **Who uses a good** (step 9c, `GoodsDynamics.SetUpHouseholdUse`): a good's `stage` is raw, part, finished or service. Households use finished goods and services only, `householdUsePerPerson` x population, then following spending per person and price. Of a city's reported use, its factories' inputs come first, then households, then other businesses (for example construction); a reported figure below that is raised to it. Raw goods and parts are factories' inputs plus other business use. A good with no stage splits the reported use by `economy.businessShareOfUse`, as before.
- **Zones, shops, offices and demand** (step 9d, simulator only; `PeopleDynamics`): every industry belongs to a zone, and a city has zoned land per zone in company slots (`CitySnapshot.zonedLand`; not reported = its companies × `economy.initialSpaceRatio`, extractors × `initialExtractionLandRatio`). Companies open only into free land of their own zone: industrial for **local** demand for their good (the city's own use against its capacity; export chances do not count, as in CS2), shops (commercial) where residents spend more than they can serve, offices for demand for office services (their city's use plus what the region buys from them) where graduates are free, extractors whenever a lot is free and they are busy. Every company still needs idle workers (shops excepted: they hire as people arrive). Companies close on idle capacity. Local jobs are city services (`serviceJobsPerHome` × homes: they stay when people leave), shop jobs (shop sales × jobs per unit: they follow residents' spending, with a lag) and other local businesses. A city with people that reports no shops gets shops sized to its residents' spending (`initialShopUtilisation`). Each city keeps an **estimated** demand per zone, -100 to 100 (`CitySnapshot.demand`, residential, commercial, industrial, office), in the shape of the game's bars (V-38); the mod only reads the game's, never writes it.

- **Visiting** (step 9e, simulator only; `PeopleDynamics.Visits`): residents × `visits.dayTripShare` day trips and × `overnightShare` overnight stays a period go to linked cities within `tripMaxKm` (direct links, the shortest), split by pull = attraction / (1 + km / `distanceDecayKm`), attraction being a city's shops' capacity for the visit good; tourists from abroad are `touristRate` × attraction. What they spend (`dayTripSpending`, `overnightSpending`, `touristSpending`) is taken from their home's use of the visit good and added to the visited city's, so between the region's cities spending is moved, never made or lost; nobody moves. Each visitor puts `tripLoad` on its link (as commuters, so congestion follows). A city's snapshot reports its visiting as estimates (`CitySnapshot.visits`: trips out, visitors and tourists in, spending in and away, already inside the reported use of the visit good); from the game the mod only reads them (V-42) and credits the loaded city's trips out to the closed cities they reach.

A quote is a modeled price, never a shipment.

## Guarantees the tests check

- Every price is made of finite, non-negative parts that add up, congestion included, and congestion never exceeds its ceiling.
- With congestion alone, more capacity on a link never makes any price higher. With scarcity pricing as well, it can raise a price slightly (a wider road lets more cities compete for the same producer); in the random-region tests, by under 1%.
- A region city's price is at least the producer price; its premium stays within the cap.
- What a city pays is never more than importing from the world, when it can import.
- Without congestion, more supply never raises a price and more demand never lowers one. With congestion, extra supply can draw traffic onto a road another city also uses.
- Adding a route never makes any offer dearer.
- The same inputs always give the same quote.
