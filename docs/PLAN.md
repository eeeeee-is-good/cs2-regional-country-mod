# Plan: a simpler regional mod (2026-12-05)

**Status:** agreed 2026-12-05; this is the plan. It replaces the old prototype and economic model plans, now in
[archive/](archive/).

| Step | Status |
|---|---|
| 1. Slim down | **Done** 2026-12-05. Tag `full-model-2026-11` keeps the full model. 1,085 tests pass (Engine 372, Scenarios 705, region folder 8). |
| 2. Find the game hooks | Next |
| 3-6 | Not started |

## Why

The project grew from a research plan written for two developers, multiplayer and research-grade proof. What it
should be is simpler: **connect your Cities: Skylines II cities into a region or country.** Two requirements:

1. **It reacts to your decisions.** What you build in one city changes the others: what goods cost, where people go.
2. **It stays stable.** The economy must never spiral or die because of the mod.

Realism stays only where it stops nonsense. For example, the game should not be able to spawn people from nowhere,
so the region has a limited pool of people.

The project is one developer from now on. All team process goes.

## The model

1. **Region.** Cities, links between them (road, rail or ship, with a distance) and the world market, reached through
   outside connections.
2. **Trade.**
   - Each city reports what it makes and uses of each good.
   - A city buys from the cheapest source after freight and the import tariff.
   - A producer's price rises when the cities buying from it want more than it has spare (scarcity). It never rises
     above what importing from the world would cost.
3. **Tariff.** One import tariff on goods from the world. It is the only policy for now. Subsidies and every other
   planned policy are cut.
4. **People.**
   - The region has a set population. Moves between cities cancel out: someone who arrives in one city left another.
   - People move along links toward jobs.
   - Arrivals from abroad are a limited trickle. People emigrate when unemployment is high.
   - Workers commute over short links (up to 60 km). There is no economic need for this; it is kept for the traffic.
5. **Time.** The region moves forward in periods. A period is one in-game day played in any city.
6. **Closed cities.**
   - Cities you are not playing keep being simulated roughly, as numbers: production, use, companies, population,
     jobs. This is the simulator built in Phases 2 and 4, which now becomes part of the mod instead of a test tool.
7. **Catch-up when a city loads.** The mod changes the city toward what was simulated while it was closed:
   - **Companies leave** an industry that shrank. Their buildings stay standing and empty. Buildings are never deleted.
   - **Households move out** if the city lost people to its neighbours. Their homes stay standing and empty.
   - **Growth:** the mod does not create companies. It raises the real demand for that industry for a while, and the
     game builds or fills buildings itself.
8. **While you play.**
   - Imported goods cost what the region says.
   - The number of people who can move in is limited by the region's spare people.
   - Commuters from linked cities appear as traffic.
   - A panel shows the region: who trades with whom, prices, population, and what catch-up did.

## Stability rules

These are the guarantees behind "the economy shouldn't randomly die". Each one gets a test.

| Rule | What it prevents |
|---|---|
| The world market is always available, so no city is ever cut off from a good | Shortages that collapse a city |
| A city's price stays between the producer price and the world import price (plus tariff) | Runaway prices |
| Prices move at most 2% of the producer price per period | Sudden shocks |
| Moves between cities cancel out, and arrivals from abroad are capped | People appearing from nowhere |
| Catch-up is capped per load (proposed: at most 15% of an industry's companies and 10% of households) and spread over the first 3 in-game days. A city closed for a long time catches up over several loads | A city emptied in one go |
| Every game effect has a maximum size, a log entry and an off switch in the settings, and turns itself off if a check fails | A bug quietly wrecking a city |
| Random regions run for hundreds of periods without growing swings, collapse or negative numbers | Feedback loops nobody thought of |

## What stays and what goes

Before anything is deleted, the current state gets the tag `full-model-2026-11`, so it can always be recovered.

| Part | Now | Plan |
|---|---|---|
| Engine: routes, freight, cheapest source | `RouteGraph`, `LandedCostEngine` | **Keep**, simplified |
| Engine: scarcity pricing | `ScarcityEvaluator` | **Keep** |
| Engine: gradual prices | `SignalPlanner` | **Keep** |
| Engine: supply rule (trust in reported figures) | `SupplyRule` | **Keep**, simpler: a figure is used or it isn't |
| Engine: tariffs and subsidies | `PolicyEvaluator` | **Keep tariffs only**; remove subsidies and budgets |
| Engine: data ageing, exposure report | `Freshness`, `ExposureReport` | **Remove**: closed cities are simulated and caught up instead |
| Engine: replay hashes | `InputHasher`, pinned hashes | **Remove** |
| Engine: 7-rule invariant checker | `InvariantChecker` | **Replace** with the stability tests above |
| Simulator: goods, people, migration, commuting, businesses | `GoodsDynamics`, `PeopleDynamics`, `RegionSimulation` | **Keep**: it now runs closed cities. Add the catch-up calculation |
| Contracts: JSON schemas, golden files, versioning rules | `Contracts/` | **Replace** with plain C# classes saved as JSON, with one version number in each file |
| Region store: inbox, conflicts, hashes, crash recovery | `RegionStore/` | **Replace** with a plain region folder (one file per city plus the region file), written safely (write a temporary file, then rename) |
| `regions` command-line tool | `ScenarioRunner/` | **Remove**: the sandbox covers it |
| Sandbox | `RegionsPlayground/` | **Keep**. Add a catch-up preview: "load this city after N periods, and this is what changes" |
| Tests | about 1,500 | **Keep** the tests of kept parts, delete the rest, add the stability and catch-up tests |
| CI | three operating systems | **Windows only**. Three were for cross-machine replay hashes |
| Mod skeleton | branch `feature/b1-mod-skeleton` | **Reuse** as the start of the mod |
| Docs | research log, handoff, map spec, ARCHITECTURE, ASSUMPTIONS and two plans: about 54,000 words | Move to `docs/archive/` as background. Keep this plan and a short `docs/GAME_HOOKS.md`: the game checks below, taken from ASSUMPTIONS.md |
| CLAUDE.md | rules for two developers | **Rewritten** short for one developer (done with this plan) |

## Game checks

Nothing has run in the game yet, and each effect depends on a game hook nobody has confirmed. Each hook is checked
by reading the game code first, then by one queued test on a disposable copy of a save. **If a hook can't be found or
isn't safe, that feature only shows information in the panel and doesn't change the game.**

| Need | Used for | Check ([GAME_HOOKS.md](GAME_HOOKS.md)) |
|---|---|---|
| Load and save signals; a folder the mod can write to | Everything | V-04, V-05 (partly verified) |
| Read production and use per good, company counts, population, jobs, unemployment | Reporting a city | V-10 to V-13 |
| Change what one city pays for imported goods, without changing prices everywhere | Trade | V-17 (the hardest one) |
| Limit how many people move in | Migration | new V-33; see V-23 |
| Make a company leave without deleting its building | Catch-up | new V-34 |
| Make households move out without deleting homes | Catch-up | new V-35; see V-23 |
| Raise the real demand for an industry (not just the bar on screen) | Catch-up growth | V-21 |
| Add commuter traffic at an outside connection | Commuting | V-24 |

## Steps

Each step ends with `dotnet build` and `dotnet test` passing and is merged on its own.

1. **Slim down.** Tag `full-model-2026-11`, then:
   - remove what the table says to remove;
   - replace Contracts and the region store with the plain versions;
   - move the old docs to `docs/archive/` and write `docs/GAME_HOOKS.md`;
   - switch CI to Windows only.

   The sandbox must still work and the kept tests still pass.
2. **Find the game hooks** by reading the game code (no game run). For each row in the game checks table: is
   there a safe way to do it, and how? This decides what the later steps can promise, so it comes before more model
   work.
3. **Catch-up and stability in the model.**
   - Add the catch-up calculation: who leaves, who moves out, which demand to raise, all with caps.
   - Add region time, and the population pool across loaded and closed cities.
   - Add the stability tests.
   - Add the catch-up preview to the sandbox.
4. **The mod reads and reports.**
   - The skeleton mod runs in the game through the shared test queue.
   - It reads the city's figures and writes the city's file on save.
   - It changes nothing in the game. The test confirms the city behaves exactly as without the mod.
5. **The mod reads the region.**
   - When a city loads, the mod reads the other cities and works out its prices, migration allowance and catch-up.
   - It shows them in a panel and changes nothing yet.
6. **Effects, one at a time**, each capped, logged, with an off switch, tested on a disposable copy:
   1. catch-up (companies leave, households move out);
   2. the migration limit;
   3. import prices;
   4. demand for growth;
   5. commuter traffic.

   Within each test round, the checks for several effects are bundled into one queued test where possible.

## Decisions taken (2026-12-05)

- **One developer.** No team process.
- **Inflation:** not needed. It was never built.
- **Policies:** keep the import tariff; cut subsidies and every other planned policy.
- **Migration:** stays, as a limited regional population pool.
- **Commuting:** stays, for traffic.
- **Closed cities:** simulated while closed.
- **Catch-up at load:** allowed, by making companies leave and households move out. Buildings stay. This replaces
  the old rule against changing a city at load.

**Still ruled out:**
- shipping actual goods between saves;
- moving actual citizens between saves;
- editing a save file outside the game;
- faking the demand bar;
- writing to the city's money without a verified hook.

## Open, with proposed defaults

Change any of these during review:

- **Catch-up caps:** 15% of an industry's companies and 10% of households per load, spread over 3 in-game days.
- **Period length:** one in-game day played, in any city.
- **Goods:** start with a handful of the main industrial goods (names confirmed against the game's resource list,
  V-10), then the rest.
- **Arrivals from abroad:** a small fixed rate per period, as in the Phase 4 simulator.
- **Tariff:** one percentage for the whole region, set in the region file or the sandbox, applied to world imports only.
