# Step 12: connecting real cities (2026-12-06)

Suites: [CS2Integration/tests/step12a.json](../CS2Integration/tests/step12a.json) and
[step12b.json](../CS2Integration/tests/step12b.json), run through the shared test queue (`qa.py run`). The game was
never started, closed or restarted by hand.

## Environment

- Game **1.7.0f1 (1452.d68f)**, `Game.dll` SHA-256 `7E90CBAF…6593B2760` (V-01). Mod RegionsCS2Integration **0.3.0**
  (branch `feature/step12-connect`) with Regions.Contracts and Regions.RegionalEngine shipped beside it, and the Region
  panel (`RegionsCS2Integration.mjs`). The user's own playset (same 85 assemblies as step 11).

## Saves

| Save | Role | SHA-256 (.cok) |
|---|---|---|
| `Pittman Center 5` | source, only loaded | `d678131d19b05a7c90b1df72c876354d479548da98dcb126c6e8b77ce2aade75`, unchanged |
| `Cheltenham` | source, only loaded (city "Cheltenham", 31,000 people, a 57 km map) | `0cd04a45e91fa34dd57aff851f8be3185e4bfa9cedc8f4e8482b265e69fb8f1a` before and after, file date 2026-11-05 unchanged |
| `Regions 12 Pittman` | copy made by the game | `656fd74e90c3762a8b68d1f28abc21a31e117dcbd46192d1237a4da5ac1a384b` |
| `Regions 12 Cheltenham` | copy made by the game | `fb180fbd572773ace0707cceff96f8e880d02ab47235f5095c1c32e519adc663` |
| `Regions 12 Pittman saved` | copy after it published to the region | `493c27990eb602f52bec41bb9ceefff12c3aa6b93a25782f61fee2fec72ebc90` |

## Round A (queue 20261206-123756-958): 12 of 12 checks passed

Load each source, save a copy (the mod writes the city's figures), read. Both cities wrote their outside connections and
the game's prices: Pittman Center 24 road, 5 rail, 1 ship and 30 air connections; Cheltenham 11 road, 3 rail, 4 air;
35 of 36 goods priced (Steel 20, Software 40). Each highway is two connections (one per direction).

## In the sandbox (offline)

Game cities listed both; "New region" made a map with the game's figures and goods (4 office goods weightless, 4 shop
and leisure goods local); linked by road (80 km, `road@7180,1380` to `road@-28670,5160`) and rail (90 km); Pittman Center
given the world connection (150 km). Saved as region `test-12` under `ModsData/Regions/test-12`.

## Round B (queue 20261206-124651-4787): 10 of 10 checks passed, 2 pictures confirmed

Load each copy; `regions-view`; open the Region panel; picture; save Pittman Center (publishes).

- Both cities found the region: `'Pittman Center' is city 'pittman-center' of region 'test-12' (2 cities, 2 links)`, and
  the same for Cheltenham. Each saw the other as its one neighbour, "Road 80 km / Rail 90 km", with its population, and
  no problems.
- Pittman Center published its figures to the region after the save (seq 8).
- Cheltenham's view: 18 of its goods cheapest from Pittman Center (Beverages 55 against 123 from the world, Food 50
  against 118); Pittman Center's: everything from the world through its own port, except Lodging (from Cheltenham).
- Pictures (`region-pittman.png`, `region-cheltenham.png`, inspected at 1400 px; decision `confirmed` recorded with
  `qa.py judge`): the Region panel is open at the top left with the city and region, the neighbour with its population
  and links, and the goods table with use, output, cheapest source, price and world price.

**Found and fixed after round B (offline, sandbox only):** Lodging was offered from a neighbour. The game flags it
tradable; it is a leisure good, sold where it is. The sandbox now makes leisure goods local (and takes every good's flags
from a reading with prices, including goods priced 0 such as Lodging); region `test-12` was saved again with the fix. The
mod's code did not change, so no new game round was needed.

**Incident during the work:** a compile-only build of the mod with `-p:NeedBuild=false` still ran the toolchain's
deploy and emptied `Mods/RegionsCS2Integration` while another agent's round was running (the game kept the loaded mod in
memory; that round was not affected). The mod was restored through the queue (`-Queue -Project`, deploy only, queue
20261206-122829-1274), and the project now has a guard (`-p:RegionsCompileOnly=true`) that switches the post-processor,
deploy and UI build off; checked with a verbose build that nothing is copied.

## Not verified here

- Freight and prices are the default model's (road 2 + 0.1 a km per unit) against the game's prices (Steel 20), so
  freight dominates; calibrating them is open. Real volumes (a link carries 18,000 a day) are far above the default
  link capacities, so congestion is at its ceiling.
- Key stability across save and reload (V-08) is assumed from the code; compare readings when it matters.
