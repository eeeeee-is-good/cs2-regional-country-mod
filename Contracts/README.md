# Contracts: the region's data

Plain C# classes for what is saved in a region folder, and what a price quote looks like. No schemas: the classes
are the definition. Every saved file carries `version` (now 2, see `DataVersion`); bump it when an old file can no
longer be read as it is.

| Class | File | Written by | Read by |
|---|---|---|---|
| `RegionManifest` | `region.json` | you (later the region UI) | engine, mod (to find its city id) |
| `CitySnapshot` | `cities/<cityId>.json` | the mod when a city is saved, or the simulator | engine |
| `QuoteResult` | not saved | engine | sandbox, tests, later the in-game panel |

The applied prices (`SignalState`, `signals.json`) are defined in the engine. See [RegionStore/README.md](../RegionStore/README.md) for the folder.

## Rules

1. **null means unknown, never zero.** `0` is a measured zero. A city whose output or local use is unknown does not sell.
2. Files are UTF-8 without BOM, LF line endings, camelCase names, enums as names, explicit nulls. Unknown properties are rejected so typos show up (`RegionJson` in RegionStore).
3. A city's `seq` starts at 1 and goes up by one each time it publishes. The region folder only accepts a newer `seq`, so loading an older save never overwrites newer figures.
4. `endpointKey` identifies an outside connection within its city, stable across saves (V-08). It is never an ECS entity index.
5. `cityId` comes from `region.json`. Until save identity is verified (V-15), the mod finds its id by matching `saveRef`.

## How a price is worked out

See `RegionalEngine/src/LandedCostEngine.cs`.

- **Offers:** one per other city that reports the good, plus one per world connection of the destination.
- **City offer:** producer price + scarcity premium + freight along the cheapest usable route. No customs between cities.
- **World offer:** world price + freight to the city + the import tariff (`worldPrice × adValoremPercent / 100 + specificPerUnit`).
- **Freight per link:** `fixedCost + costPerKm × distanceKm`. A link is usable when it is not broken, its mode has a cost, the good can travel by that mode, and both ends are transport connections that list the mode. Utility connections never carry goods.
- **Spare to sell:** `output − local use`, capped by capacity when capacity is known (`SupplyRule.cs`).
- **Demand:** `local use − output` when both are known (`DemandRule`).
- **Scarcity pricing** (when `parameters.scarcity` is set; `ScarcityEvaluator.cs`):
  - Each supplier is a small market at its gate. Its supply curve is flat at the producer price up to its spare, then rises: `base × (1 + min(maxPremium, premiumSlope × (q / spare − 1)))`.
  - Each city with a deficit that can reach the supplier leans on it while it is no dearer than its next-best option (another supplier, or the world). The cleared price is the lowest price where supply covers that demand, so the world price acts as a ceiling.
  - Competing suppliers are cleared together until nothing changes. This is deterministic.
  - A city leans on one supplier at a time; its demand is not split.
- **Choice:** the cheapest eligible offer; a tie goes to the earlier offer (city offers by id, then world offers by key).
- **Exclusions,** first reason that applies: `UnknownResource`, then `NoPath` or `ModeIncompatible`, then `UnknownSupply`, then `NoSupply`.

A quote is a modeled price, never a shipment.

## Guarantees the tests check

- Every price is made of finite, non-negative parts that add up.
- A region city's price is at least the producer price; its premium stays within the cap.
- What a city pays is never more than importing from the world, when it can import.
- More supply never raises a price; more demand never lowers one.
- Adding a route never makes any offer dearer.
- The same inputs always give the same quote.
