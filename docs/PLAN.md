# Plan: a regional mod that reacts and stays stable

**Status:** agreed 2026-12-05, steps rewritten simulator-first on 2026-12-05. This is the plan. The old prototype and
economic model plans are in [archive/](archive/).

| Step | Status |
|---|---|
| 1. Slim down | **Done** 2026-12-05. Tag `full-model-2026-11` keeps the full old model. 1,085 tests pass. |
| 2. Settings and groups | **Done** 2026-12-05. Every number is a setting (`ModelParameters`, defaults in `RegionDefaults`); goods, industries and people groups are lists; cities are grouped models (`CityModel`); the sandbox has a settings editor and a good selector. |
| 3. Time and play sessions | **Done** 2026-12-05. `PlaySession`: region clock, one loaded city, play days, save, switch, close, changes; closed cities move on as the mod's estimates; runs on the region folder or in memory. Sandbox: Play panel. |
| 4. Game stand-in and mod split | **Done** 2026-12-05. `RegionMod` project (the mod: city model, storage, `ModRuntime`), reaching the game only through `IGameCity`. `GameCity` stand-in plays the loaded city like unmodded CS2. Effects (import and export prices) switch on and off in the settings, bounded by `maxPriceChange`. |
| 5. Congestion | **Done** 2026-12-05. Capacities per mode, link and world connection; freight rises with use up to a ceiling; flows and prices solved together (all goods); buying from several sources; congestion shown as its own price part. Sandbox: busy links in red, capacities editable. |
| 6. People | **Done** 2026-12-05. Regional population pool: the loaded city's newcomers are taken from linked closed cities (or a trickle from abroad), leavers go to linked cities with homes; immigration limit (V-33) and commuters (V-24) as switchable effects; commuter traffic adds to congestion; abroad ledger. |
| 7. Closed cities and catch-up | **Done** 2026-12-05. On load, the city's save is compared with the mod's estimate: companies leave (V-34) and households move out (V-35) within caps, spread over 3 days, buildings and homes kept; industries that grew get raised demand (V-21); the rest is caught up on later loads. Preview before loading. The people ledger counts catch-up moves once, and the last day's moves are settled on save. |
| 8. More goods and supply chains | **Done** 2026-12-05. Industries use inputs (counted as use; their price sets the margin, so a dearer input spreads down the chain); "chains" example with grain, food, ore and steel. Output follows what a producer can sell: unsold surplus is exported when that pays, otherwise producers make what the region buys. World goods come in through any reachable port, so no linked city is cut off. |
| 9. Long stability runs | **Done** 2026-12-05. 30 random chain regions, each played for a year in random order with random changes, stay sane (finite prices within 20x the base, output within capacity, companies x0.68-1.28, region population x0.90-1.00); with one city loaded for 400 days, price swings never grow (congested regions keep a small, steady jitter); long runs are deterministic. Fixes: margins measured against the input cost at the start (a dear input shrinks output only by how much dearer it got), slower company growth (2%) and closing (1%). 1,568 tests pass. |
| 9b. Population | **Done** 2026-12-05. Every city has local jobs (shops and services) that follow its people (at least 40% per person when its jobs are not reported), so a one-industry town no longer empties out: people who leave for lack of work leave their local jobs behind, and the decline stops (the user's steel town: 6000 -> about 3550 people, then holds; it used to fall to a few hundred). Homes are built where jobs are open and few homes are free, at most 0.3% a period, and only on land zoned for homes (default 1.2x the homes; a closed city never zones by itself). Departures from a closed city are capped at 1% of a group a period, moves into the loaded city included; people move between cities only for an unemployment gap above 1 point, and movers leave their local jobs behind (up to one job per person), so a neighbour of a growing city loses a few percent, not half (tested: a city the player never touched kept 97% while a zoned neighbour grew 61%). A factory needs workers: output is capped at capacity x the share its city can staff (people plus commuters in, against local jobs plus every industry's jobs at full capacity), so a small town cannot run more factories than its people can staff. Changes: zone homes and industrial space (%). Sandbox: population, homes and zoned land per city, population on the map, a warning when an industry needs far more workers than the city has, homes in the chart. 1,612 tests pass. |
| 9c. Finished goods and longer chains | **Done** 2026-12-05. Goods have a stage (raw, part, finished; not set = as before). People buy finished goods only: population x use per person (a setting per good), then following spending and price; raw goods and parts are factories' inputs plus other business use. "chains" example: grain -> food, ore -> steel, oil -> plastics, cars from steel and plastics, five cities with people, balanced on day 0. The world always buys exports, at the good's fixed export price (default its producer price, no freight off, as CS2 1.7.0f1 does); only a city with no route to a port makes just what the region buys. The game's export price is fixed, so the mod's export-price effect only reports; its import effect moves the game's import price toward the region's, within maxPriceChange and never below the good's fixed price (V-17); the game's own import price rises with a city's imports, in the stand-in too. Cost passes down the chain (tested: a steel tariff, a jammed plastics road: fewer, dearer cars); the sandbox shows each input's cost per unit made. Fixed a cycle: a factory using all of an input its city makes saw its input price jump between its own and the import price; now it pays a mix. 20 random regions with three-step chains and people pass the long runs; swings do not grow up a chain. 1,668 tests pass. |
| 9d. Commercial, office and demand | **Done** 2026-12-06 (simulator only: in the game the mod only reads zoned land and demand, V-37 and V-38, and never writes the demand bars). Every industry has a zone (extraction, industrial, commercial, office) and a city has zoned land per zone; companies open only into free land of their own zone, where that zone's demand is positive: industry for **local** demand only (as CS2; a neighbour's shortage or a dear export no longer grows it), shops for residents' spending, offices where office services are wanted and graduates are free, extractors whenever a lot is free. Local jobs are city services (0.3 per home; they stay when people leave, replacing the 9b ratchet), shops that sell a local "services" good and follow spending with a lag, and other local businesses. Office services are weightless: no freight, no traffic, tariffs apply, traded with the world. Each city has an estimated demand figure per zone (R, C, I, O, -100 to 100) in the day records and its snapshot; the sandbox shows them as bars, zoned against built land, and zoning per zone in "Make a change". "chains" has shops everywhere and offices in Carford and Ironvale, balanced on day 0 with demand at 0. 1,690 tests pass. |
| 9e. Visiting | **Done** 2026-12-06 (simulator only: in the game the mod only reads visiting, V-42, and never creates visitors). Residents take day trips (2% a day) and overnight stays (0.2%) to linked cities within 100 km, split by pull (a city's shops' capacity, halved at 50 km), and tourists come from abroad (1% of a city's shops' capacity a day). What they spend on the shops' services moves from home to the visited city, so shop sales, shop jobs and commercial demand follow; between the region's cities nothing is made or lost, and nobody moves (populations, the people ledger and catch-up are unchanged). Visitors take room on links like commuters, so busy tourist routes make freight dearer. The loaded city's tourists and residents' trips out are the game's own; the mod reads the trips out (`CitySnapshot.visits`, estimates) and credits the closed cities they reach. Sandbox: visitors in and out and tourists per city, visitors on links, chart, settings. Random staged regions get random visiting. 1,701 tests pass. |
| 9f. Testing pass | **Done** 2026-12-06. Every setting at 0, 1e9, -1, NaN and infinity (836 cases, by reflection) is refused by name or plays a year sanely; everything on for three game years with the people ledger checked daily; one day with 20 cities 857 -> about 140 ms (same results to the last bit); the mod's files written mid-game, read back and continued give byte-identical days, damaged files fail with their name and write nothing; a 200,000 metro beside a 3,000 town; cities added and removed, an older save, a new empty city, bulldozing and de-zoning (decisions below). Fixed: sorted dictionaries read back in culture order (results drifted after a file round trip), null lists in damaged files crashed later, unchecked settings (max price change, commuter load, catch-up, game rates, null blocks, huge price sensitivity), a free good (price 0) stopped its industry, catch-up lost up to half a person per load; the mod now checks the settings every day. Visitors: a town of 3,000 next to a city of 200,000 got 4,400 visitors a day, so home shops now compete with destinations (`visits.homeWeight`, 1; 0 = as in 9e). Price flicker with scarcity and congestion: investigated, left. 1,790 tests pass (was 1,701; suite about 3.5 minutes; the three-year runs carry [Trait("Category", "Long")], skip them with `dotnet test --filter "Category!=Long"`). |
| 10. Find the game hooks | **Done** 2026-12-05 (code reading; runtime checks are in steps 11-13). The game had updated to **1.7.0f1**; every row was re-read there ([GAME_HOOKS.md](GAME_HOOKS.md)). Found without Harmony: import prices per good through the connections' `TradeCost.m_BuyCost` (V-17, only upward from the fixed price), immigration limit by pausing `HouseholdSpawnSystem` (V-33), companies and households leaving through the game's own `MovingAway` (V-34, V-35), raised demand by writing the per-good company demand (V-21, fills empty buildings), commuters readable per gate and addable at a gate (V-24); zoned land, demand per zone, tourists and use per good can be read (V-37 to V-42). **Not found: a city-local export price (V-36 false)**, so export prices are information only. Contradicts the simulator: prices are fixed and global, imports get dearer the more a city imports, the world buys every export at the fixed price with no freight off, industry grows only for local demand. |
| 11. The mod reads and reports | **Done** 2026-12-06. Read only (`CS2Integration`, 0.2.0): reads the loaded city once a game day and on save (population, education, workers, homes, the game's demand bars, tourists, and per good production, use by consumer, net trade, companies and workers), logs it, and after each save writes `ModsData/Regions/_readings/<city>.snapshot.json` (a CitySnapshot, seq + 1) and a full reading. Two queued rounds on disposable copies of Pittman Center 5 (19/19 and 21/21 checks); the region folder reads the files back byte for byte; the source save's checksum is unchanged ([testlogs/2026-12-06-step11-read.md](../testlogs/2026-12-06-step11-read.md)). Fixed in round 1: zeros reported for people not yet counted after a load. Open: V-15 (load a copy with the mod removed), readings right after a load are not settled. |
| 12. Connecting cities | **Done (information only)** 2026-12-06. The mod also reads each city's outside connections and the game's prices; the sandbox (**Game cities**) makes a region from the cities the mod has read, links their real connections and saves `ModsData/Regions/<region>/region.json`; in the game the city finds its region by name, publishes its figures after each save, reads its neighbours' and shows in the **Region** panel where each good would come from and at what price. Two queued rounds on copies of Pittman Center 5 and Cheltenham (12/12 and 10/10 checks, panel pictures confirmed); both source saves unchanged ([testlogs/2026-12-06-step12-connect.md](../testlogs/2026-12-06-step12-connect.md)). Not yet: the immigration allowance and catch-up in the panel; calibrating freight against the game's prices. |
| 13 | Not started |

## Why

**Connect your Cities: Skylines II cities into a region or country.** Two requirements:

1. **It reacts to your decisions.** What you build in one city changes the others: what goods cost, where people go,
   how busy the roads between them are.
2. **It stays stable.** The economy must never spiral or die because of the mod.

Realism stays only where it stops nonsense. For example, the game should not be able to spawn people from nowhere,
so the region has a limited pool of people.

## How we get there: simulator first

**The whole mod is built and tuned in the simulator before any of it goes into the game.** The simulator runs the
region the way the game will: **one city is "loaded"** (the one you are playing) and the others are closed and
simulated roughly, exactly as the mod will do in CS2.

The simulator has the same two parts the real mod will have:

- **A stand-in for the game.** It plays the loaded city the way CS2 does *without* our mod: people move in whenever
  there is demand, imports cost the same however much you import, businesses open and close with demand. Because it
  behaves like the unmodded game, each mod effect can be seen working (mod off: the city fills with people from
  nowhere; mod on: it can't).
- **The mod.** The region folder, the pricing engine, the rough simulation of closed cities, and the effects with
  their caps. It talks to the "game" only through a small interface:
  - read the city's figures;
  - set what the city pays for imports;
  - limit immigration;
  - make companies leave;
  - make households move out;
  - raise demand for an industry;
  - add commuters.

Going into the game later means writing a CS2 version of that interface. The mod code stays the same.

### Grouped, not individual

Nothing is simulated one building or one person at a time. Everything is **groups with numbers**:

- **Goods:** a list (steel, food, ...), each with its prices and the transport modes it can use.
- **Industries:** a list. Each makes one good, may use other goods as inputs, and has a number of companies with a
  capacity and jobs per company.
- **People:** households in a few education groups, with jobs and homes counted per group.

The lists are data, not code, so adding or removing a good, an industry or a group is an edit to a table.

### Every number is yours to change

**Every number in the model is a setting with a default**: prices, transport costs, link capacities, the congestion
curve, how fast prices move, how sensitive buyers are, migration rates, catch-up caps, everything. Settings live in
the region file, and the sandbox has a settings panel to edit them and see the effect straight away. No number is
fixed in the code.

## The model

1. **Region.** Cities; links between them (road, rail or ship, with a distance and a capacity); and the world market,
   reached through each city's outside connections.
2. **Time.** The region moves forward in periods. A period is one in-game day played in the loaded city. Closed cities
   move on with the region.
3. **Trade.**
   - Each city makes and uses goods (from its industries and its people).
   - A city buys from the cheapest source after freight, congestion and the import tariff. When one source gets
     dearer as more is bought from it, a city can buy from two or more at once.
   - A producer's price rises when the cities buying from it want more than it has spare (scarcity).
4. **Congestion.** Every link and every world connection has a capacity per day. Freight on it rises the busier it
   is: almost flat when quiet, a little dearer at capacity, steeply dearer beyond it, up to a ceiling (proposed: 4×
   normal freight). There is no hard limit. This includes imports: a region importing a lot through one road pays more
   for its imports. Commuters count toward how busy a link is.
5. **Tariff.** One import tariff on goods from the world, the only policy.
6. **People.**
   - The region has a set population. Moves between cities cancel out: someone who arrives in one city left another.
   - People move along links toward jobs. Arrivals from abroad are a limited trickle; people emigrate when
     unemployment is high.
   - The loaded city can only take in as many people as the region has to spare.
   - Workers commute over short links. This adds traffic and congestion, and that is why it is kept.
   - Every city has local jobs besides its industries' jobs: city services (per home; they stay when people leave),
     shops that follow what residents spend, and other local businesses. Homes are built where jobs are open, only on
     land the player zoned; companies open only into land zoned for their kind (extraction, industrial, commercial,
     office) where that zone's demand is positive, and a factory makes only as much as the city's workers can staff.
7. **Closed cities.** Simulated roughly with the same groups: industries, companies, people, jobs.
8. **Catch-up when a city loads.** The mod changes the city toward what was simulated while it was closed:
   - **companies leave** an industry that shrank (their buildings stay standing and empty; buildings are never
     deleted);
   - **households move out** if the city lost people (their homes stay standing and empty);
   - **growth:** the mod does not create companies; it raises the real demand for that industry for a while and the
     game builds or fills buildings itself.
9. **While you play.** Imports cost what the region says; immigration is limited; commuters appear as traffic; a
   panel shows the region.

## Stability rules

The guarantees behind "the economy shouldn't randomly die". Each one gets a test, run on the default settings and on
random settings within sensible ranges.

| Rule | What it prevents |
|---|---|
| The world market is always available: no city is ever cut off from a good | Shortages that collapse a city |
| Freight on a link or world connection never goes above its ceiling, so prices have an upper bound | Runaway prices |
| Prices move at most a set step per period (default 2% of the producer price) | Sudden shocks |
| More capacity on a link never makes any price higher with congestion alone; with scarcity pricing too, by at most 1% in the tests (a wider road can let more cities compete for the same producer) | Building infrastructure backfiring |
| Prices and flows settle; a city does not flip back and forth between sources | Oscillation |
| Moves between cities cancel out, and arrivals from abroad are capped | People appearing from nowhere |
| Catch-up is capped per load (default: at most 15% of an industry's companies and 10% of households) and spread over the first 3 in-game days. A long-closed city catches up over several loads | A city emptied in one go |
| Every game effect has a maximum size, a log entry and an off switch, and turns itself off if a check fails | A bug quietly wrecking a city |
| Random regions with random play order run for hundreds of in-game days without growing swings, collapse or negative numbers | Feedback loops nobody thought of |

## Steps, in order

Each step ends with `dotnet build` and `dotnet test` passing, something you can try in the sandbox, and is merged
on its own.

### In the simulator

1. **Slim down.** **Done** 2026-12-05: removed the CLI, replay hashes, invariant checker, data ageing, exposure report,
   subsidies, confidence levels, schemas and the store's conflict handling; plain region folder; old docs archived.
2. **Settings and groups.**
   - Every number in the engine and simulator moves into settings with defaults, saved in the region file.
   - Goods, industries and household groups become editable lists.
   - The sandbox gets a settings panel, and the map works with more than one good.
   - Done when: you can change any number in the sandbox and see what it does, and add or remove a good or industry.
3. **Time and play sessions.**
   - Game days and a region clock.
   - Load a city, play it for some days, save, switch to another city. Closed cities move on.
   - It all runs through the real region folder, as it will in the game.
   - The sandbox gets a play mode: a clock, the loaded city, "play N days", "switch city".
4. **Game stand-in and mod split.**
   - The loaded city is played by the stand-in, which behaves like unmodded CS2.
   - The mod talks to it only through the game interface listed above.
   - The sandbox can switch each mod effect on and off to compare against the unmodded game.
5. **Congestion.**
   - Link and world connection capacities; freight rising with use, up to its ceiling.
   - Flows of goods (and later commuters) worked out together with prices until they settle; buying from more than
     one source.
   - The sandbox colours links from quiet to jammed and shows congestion in each price.
6. **People.**
   - The regional population pool, migration along links, arrivals and departures abroad.
   - The immigration limit on the loaded city.
   - Commuting, adding to link traffic.
7. **Closed cities and catch-up.**
   - Closed cities simulated with company counts per industry.
   - On load: companies leave, households move out, demand is raised for growth, all capped and spread over days.
   - The sandbox previews what will happen when a city loads, then shows it happening.
8. **More goods and supply chains.** A handful of main goods, with industries that use other goods as inputs, so a
   shortage of one good spreads along the chain.
9. **Long stability runs.** Random regions, random settings, random play order (for example one city played for a
   year while the others stay closed), hundreds of in-game days. Fix whatever they find.
9b. **Population.** **Done** 2026-12-05.
   - Local jobs (shops and services) per person, in every city; they follow its people. Those who leave the country
     for lack of work leave theirs behind, so a city whose industry dies shrinks and then holds.
   - Homes are built where jobs are open, unemployment is low and few homes are free, only on land the player zoned
     for homes. Zoned industrial space is the room companies can open into.
   - Departures from a closed city capped per period; a small dead band on migration so people do not slosh between
     cities.
   - A factory needs workers: output is capped by the share of its capacity the city can staff.
   - Sandbox: population, homes and zoned land per city; population on the map; zoning changes; a warning when an
     industry needs far more workers than the city has.

*Simulator only: steps 9c to 9e make the stand-in and the closed-city estimates behave like CS2; the mod's in-game
effects stay the existing list (import prices, immigration limit, commuters, catch-up; since 9c the export price is
information only, see 9c).*

9c. **Finished goods and longer chains.** **Done** 2026-12-05.
   - People buy finished goods only: each good has a stage (raw, part, finished). A finished good's household use is
     people x use per person (a setting per good), scaled by spending and price. Parts and raw goods are used only by
     factories, plus an optional use by other businesses (for example construction).
   - Shops are the local jobs, not a separate step.
   - The world always buys exports. Changed during 9c by the step-10 reading of CS2 1.7.0f1: the world pays the good's
     fixed price (a setting per good, default its producer price), with no freight taken off, and there is no city-local
     export price, so the mod's export-price effect now only reports the region's price. The game's own import price
     rises with a city's imports; the mod can move it toward the region's price, but never below the good's fixed price
     (V-17: the trade cost on top of the fixed price cannot be negative).
   - Default goods: grain -> food; ore -> steel; oil -> plastics; cars need steel and plastics (a good with two
     inputs).
   - Cost passes down the chain: dearer steel means fewer cars and dearer cars; a steel tariff shows in the car
     city's car price. The sandbox shows how much of a price comes from its inputs.
   - The growth loop (jobs -> people -> demand -> jobs) is bounded by zoned land and staffing (9b).
   - Stability runs get three-step chains with people, and a test that swings do not grow from one step of a chain to
     the next.
   - Optional: buyers keep their supplier unless another is cheaper by a set margin, only if the swing tests show
     buyers flipping.
9d. **Commercial, office and demand.** **Done** 2026-12-06. What was built (decisions in brackets):
   - Zones: an industry's `zone` (default industrial; farms, mines, oil wells: extraction); a city's zoned land per
     zone in company slots (not reported: companies x 1.5, extractors x 1 because CS2 fills free extractor lots); old
     files' per-industry space becomes the zone's land. Zoning per zone in "Make a change"; zoning less never demolishes.
   - Growth follows demand: industrial for local demand only (the city's own use against its capacity, as CS2's
     IndustrialDemandSystem; the 9b/9c growth on a selling premium is gone), shops for residents' spending, offices for
     demand where graduates are free (their demand also counts what the region buys from them: nothing has to travel),
     extractors whenever a lot is free and they are busy. Companies still need idle workers of each group they employ
     (shops excepted: they hire as people arrive); closures on idle capacity as before. A city does not start an
     industry it does not have.
   - Local jobs: city services, 0.3 jobs per home (they stay when people leave, because the homes do), shops (0.09 jobs
     per unit sold) and other local businesses that make up the employment rate at the start. This replaces the 9b
     ratchet: a city whose industry dies holds at its city services (the 9b steel town: 6000 -> about 3,000, was 3,550).
   - Shops sell one local good, "Services" (meals, lodging, entertainment; 1 per person a day, plus a quarter of the value
     of the finished goods people buy as the shops' retail work; never traded). The goods themselves stay the
     households' use, so nothing is counted twice. A city with people that reports no shops gets shops sized to that.
   - Office services: one grouped good, weightless (no freight, no congestion, any mode, nothing on a link or world
     connection; tariffs apply; traded with the world at its fixed price), made by offices (mostly graduates), used by
     every factory a little and by households (0.01 per person). Buyers of a weightless good are spread over the
     sellers they reach by their spare.
   - Demand per zone (residential, commercial, industrial, office), -100 to 100, for every city (stand-in and
     estimates): in the day records and the city snapshot, labelled as an estimate. Sandbox: zoned land per zone per
     city, zoned against built, demand bars in the city panel, demand and shop/service jobs in the chart.
   - Tests: zones, shops, offices, demand, weightless and local goods; random staged regions now have shops and offices.
     Original notes:
   - Every industry belongs to a zone: extraction, industrial, commercial or office, and grows only into land zoned
     for its type (zoned land per zone type per city, editable; the sandbox shows zoned against built for homes,
     commercial, industrial and office).
   - Local jobs split into city services (fixed per person) and shop jobs that follow what residents spend, capped by
     zoned commercial land. Shops also sell services (meals, lodging, entertainment).
   - Offices make one grouped "office services" good (it can be split later, for example software, financial,
     media), used a little by factories and households. It needs well-educated workers and zoned office land, and
     trades between cities with no freight and no traffic (nothing physical moves; tariffs can still apply).
   - Demand: one figure per zone per city (residential, commercial, industrial, office), worked out from what drives
     growth (open jobs and free homes; spending against shops; margins, workers and space; demand for the office
     good and graduates). Growth in every zone follows it. The sandbox shows demand bars per city, labelled as
     estimates.
   - In the game the mod only reads the game's own demand to compare it with its estimate. It never writes or fakes
     the game's demand bar (still ruled out).
9e. **Visiting.** **Done** 2026-12-06. What was built (decisions in brackets):
   - Settings `visits` (`VisitRule`; null or no visit good = no visiting): the good visitors spend on (the shops'
     services; lodging is part of it, not a separate use), day-trip and overnight shares per resident, the longest trip
     (100 km, direct links only, the shortest of several), how pull falls with distance, spending per day visitor (0.5),
     per night and per tourist (1.5), tourists per unit of shop capacity (0.01), room per visitor on a link (0.2).
   - Trips: a city's residents travel when a linked city with shops is in reach [no competition from home: the same
     rate as the game's own Travel trips, which leave whatever lies beyond]; split by pull = shop capacity / (1 + km /
     50) [attraction derived from shops, no per-city setting]. Their spending is taken from home and added to the
     destination (scaled down so nobody spends away more than they spend), so the region's total is unchanged. Tourists
     from abroad: rate x shop capacity, adding spending but not people. [Tourists take no room at a world connection:
     the game picks their connection by mode, not by gate.]
   - The loaded city (stand-in) plays the game's own tourists and Travel trips with these rates; nobody from a closed
     city is added to it, and closed cities' trips to it are not modeled (they stay home). The mod reads its trips out
     (`CitySnapshot.visits`, estimates, V-42 read only) and credits the closed cities in reach; the rest left the region.
   - Visitors on links go into the clock (`visitorTrips`) and, x `tripLoad`, into the next day's traffic with commuters.
   - Snapshots report visiting separately, so an estimate rebuilt from a save does not take visitors' spending for the
     city's own.
   - Sandbox: visiting per city in the city panel (estimates), visitors on a link, chart series, settings block.
   - Tests (`VisitingTests`): spending moved and conserved; reach; nearer and bigger draw more; tourists add spending,
     not people; the loaded city's trips read and credited, never set; link load and dearer freight; ledger and
     catch-up unchanged; snapshot round trip; determinism; settings checked and labelled; README "Try this". Random
     staged regions get random visiting from their own generator; the year-of-play and swing tests pass. Changed: the
     "chains" balance test holds the shops' sales to 5% (visiting moves them up to 3.4%), and the zones "Try this"
     numbers (Greenfield 10,360 people, 59 shops, demand 95 without free lots).
9f. **Testing pass.** **Done** 2026-12-06. What was tested (new test classes in brackets):
   - Settings at extremes (`SettingsExtremesTests`): every number in the settings, found by reflection in a fixed order
     (goods, industries with their jobs and inputs, people groups, mode costs, tariffs, scarcity, congestion, prices,
     economy, people, visits, effects, catch-up, game: 168 numbers, 836 cases), set to 0, 1e9, -1, NaN and infinity in "chains" as
     the sandbox opens it, through `Playground.Play`. Below 0, NaN and infinity must be refused by name before anything
     runs; 0 and 1e9 refused by name or played for a year (with a switch half way) with every number finite and not
     negative, prices under the dearest offer any route could make, output within capacity. Plus 30 list and reference
     cases (missing blocks, empty lists, a good no industry makes, an industry whose good is missing, a people group
     removed, unknown inputs, duplicates, an industry using its own good, a good with no modes).
   - Everything on (`EverythingOnTests`, 8-city `BigRegions` with every good, scarcity, congestion, tariffs, visiting,
     catch-up): 4 seeds x 3 game years, random play order and changes (zoning down too); every day and every switch the
     people ledger balances (the region's people change only through flows abroad), prices stay under 20x their base,
     people stay in homes and homes on zoned land; deterministic.
   - Speed (`SpeedTests`): one played day with 15 cities and 9 goods took 310 ms, with 20 cities 857 ms; now about 70
     and 140 ms (smoke bound 2 s). Same results to the last bit (checked with fingerprints of 18 long runs before and
     after): routes from a city searched once to every city and kept, one route graph per round shared by every good,
     the scarcity market in arrays with plain loops, a solved state not validated again per quote.
   - The mod's files (`StorageRoundTripTests`): written mid-game (a city loaded, catch-up under way), read back and
     continued, four regions with mixed-case city and group ids give byte-identical days; 19 kinds of damage (cut off,
     empty, not JSON, wrong type, unknown field, null list or block, another city's file, a newer version) fail with a
     `RegionFolderException` naming the file and change no file; files stripped of everything added in 9b-9e load with
     defaults and play on; a state that is not finite is never written.
   - City sizes (`CitySizesTests`): a 200,000-person metro and a 3,000-person town, 30 km apart: the town keeps within
     its departure cap and its zoning (grows to its zoned 3,780 and stops), prices bounded, people balanced.
   - Region changes (`RegionChangesTests`): see the decisions below.
   - Price flicker: not fixed (see the decisions).
   Bugs found and fixed:
   - Read back from the region folder, every sorted dictionary used the culture's string order instead of ordinal
     (System.Text.Json makes a new one): with mixed-case ids ("Bay", "acre") the model then visited cities and groups in
     another order and results differed in the last bits, and could differ between machines. Fixed: RegionJson reads them
     ordinal (`OrdinalSortedDictionaryConverter`, also used by the sandbox's web JSON).
   - A damaged or hand-edited file with a null list or block ("people": null, "economy": null) loaded and crashed later
     with a NullReferenceException; an estimate holding another city's id was taken; a newer file was read. Fixed: the
     region folder checks nulls, the file's city and its version on read, reports every problem as a RegionFolderException
     with the file's path, and serialises before it writes (a NaN never replaces a good file).
   - Unchecked settings: effects.maxPriceChange (NaN made the loaded city's prices NaN), people.commuterLoad,
     catchUp.*, game.immigrationRate/emigrationThreshold/emigrationRate, missing (null) blocks and jobs or inputs
     (NullReferenceException), goods' priceSensitivity 1e9 (households' use became infinite at the first price fall).
     Fixed in SettingsCheck (every message names the setting; priceSensitivity at most 10), and the mod itself now runs
     SettingsCheck when a region starts, a city loads and every day, and refuses (RegionStateException) before writing
     anything. The default visit good missing from an older region (no "Services" good) means no visiting, as VisitRule
     says, and is not refused.
   - A good with a producer price of 0: the industry making it read its margin as 0 / a tiny price and stopped, and its
     households, a price of 0 against a reference of 0, reacted as to a huge change (in "chains" with free food,
     Millbrook's food plant stopped and its households' food use fell from 500 to about 2 in 60 days). A price that was
     0 and stays 0 is now no change.
   - The people ledger lost up to half a person per group at each load: catch-up dropped what was left under half a
     person, and newcomers still owed under half a person when the city closed. Now carried to the next load.
   Still needs the game (steps 11-13): whether System.Text.Json and the region folder work inside CS2 (V-03, V-05);
   how long a day takes there and whether it must run off the main thread (about 140 ms for 20 cities here); how the
   mod knows which save a city is, and that a loaded save is older than the region (V-15), and how a player adds or
   removes a city in the game; what the game's own trips and tourists look like next to a much bigger city (V-42).

### In the game

10. **Find the game hooks.** **Done** 2026-12-05 on 1.7.0f1; results in [GAME_HOOKS.md](GAME_HOOKS.md), including
    "What the game code says about the simulator's assumptions". By reading the game code (no game run): for each row in "Game checks", is there a safe
    way to do it, and how? This only reads code, so it can also be done alongside the simulator steps for an early
    warning. Also check:
    - reading zoned land that is not built on yet (homes, and industry), and zoned land per zone type;
    - whether the game reports a city's use of each good split between factories and shops/households, or only as a
      total;
    - whether outside connections always buy exports, and whether office goods are traded with them;
    - reading the game's demand values per zone;
    - how the game handles residents' leisure trips and tourists through outside connections.
11. **The mod reads and reports.** The skeleton mod (branch `feature/b1-mod-skeleton`) runs in the game through the
    shared test queue, reads the city's figures and writes the city's file on save. It changes nothing; the test
    confirms the city behaves exactly as without the mod.
12. **The mod reads the region.** When a city loads, the mod works out its prices, immigration allowance and
    catch-up, and shows them in a panel. It changes nothing yet.
13. **Effects, one at a time**, each capped, logged, with an off switch, tested on a disposable copy: catch-up,
    the immigration limit, import prices, raised demand, commuter traffic. Checks for several effects are bundled into
    one queued test where possible.

## Game checks

Nothing has run in the game yet. Each hook is checked by reading the game code first (step 10, done on 1.7.0f1), then
by one queued test on a disposable copy of a save (steps 11-13). **If a hook can't be found or isn't safe, that feature
only shows information in the panel and doesn't change the game.**

| Need | Used for | Check ([GAME_HOOKS.md](GAME_HOOKS.md)) | Code reading (1.7.0f1) |
|---|---|---|---|
| Load and save signals; a folder the mod can write to | Everything | V-04, V-05 | partly verified |
| Read production and use per good, company counts, population, jobs, unemployment | Reporting a city | V-10 to V-13, V-39 | verified; use split is derived |
| Read zoned land and the game's demand per zone | Reporting a city | V-37, V-38 | partly verified / verified |
| Change what one city pays for imported goods, without changing prices everywhere | Trade | V-17 | partly verified (only above the fixed price) |
| Change what one city's exports sell for | Trade | V-36 | **false: information only** |
| Limit how many people move in | Migration | V-33; see V-23 | partly verified |
| Make a company leave without deleting its building | Catch-up | V-34 | verified (code) |
| Make households move out without deleting homes | Catch-up | V-35; see V-23 | verified (code) |
| Raise the real demand for an industry (not just the bar on screen) | Catch-up growth | V-21 | partly verified (fills empty buildings) |
| Add commuter traffic at an outside connection | Commuting | V-24 | partly verified |
| Tourists and residents' trips through outside connections | Visiting (read only) | V-42 | verified (code) |

## Decisions taken

- **One developer.** No team process.
- **Simulator first** (2026-12-05): the whole mod is built and tuned in the simulator, with one loaded city, before
  any game work.
- **Grouped model** (2026-12-05): goods, industries and people as groups with numbers, defined as editable lists.
  No individual buildings or people.
- **Every number editable** (2026-12-05): all settings in the region file and the sandbox, with defaults.
- **Congestion instead of hard limits** (2026-12-05): links and world connections get dearer the busier they are, up
  to a ceiling.
- **Inflation:** not needed.
- **Policies:** the import tariff only.
- **Migration:** a limited regional population pool. **Commuting:** kept, for traffic.
- **Closed cities:** simulated while closed. **Catch-up at load:** companies leave and households move out, capped;
  buildings stay.
- **Region changes** (2026-12-06, step 9f; `ModRuntime.AddCity`/`RemoveCity`, `PlaySession.AddCity`/`RemoveCity`):
  - *A city added to a region in progress* joins as it reports itself, published as of today, with its links and world
    connections. Its people come into the region with it (not migrants, not from abroad); the mod's estimate starts
    from its figures (default populations if it reports none); nothing to catch up. Refused with nothing written if
    its id is taken or the region would not be valid. Allowed while another city is loaded: trade starts the next day.
  - *A city removed* (closed cities only: close it first) takes its links, world connections, published figures,
    estimate, prices and what the clock holds for it (catch-up left over, migrant offers, commuters and visitors on its
    links). Its people leave the region with it (not emigrants). Its save is the player's and is never touched.
  - *An older save loaded* (day 30 while the region is at day 200) is caught up like any load: towards the mod's
    estimate, within the catch-up caps per load, the rest on later loads. The mod does not try to tell an old save from a
    new one (the figures say nothing about it until save identity is verified, V-15).
  - *A brand-new, empty city* joins with no people and no industry and breaks nothing. Closed, it never changes (a
    closed city never zones). In the stand-in, homes follow open jobs and city services follow homes, so a city with no
    homes and no jobs stays empty even when zoned; one with a few people grows slowly on what the player zones
    (`RegionChange.HomesAdded`: zoning in people, since a percentage of nothing is nothing). In CS2 the game starts a
    city itself; the stand-in does not model founding one.
  - *The player bulldozes the loaded city's only industry*: its companies go to 0 and it never comes back by itself
    (a city does not start an industry it does not have); its workers become unemployed, some leave, the city shrinks
    and holds; buyers turn to other cities or the world.
  - *De-zoning below what is built* demolishes nothing (homes and companies stay); there is simply no free land, so
    nothing grows until the player zones again.
- **Settings ranges** (2026-12-06, step 9f): every number in the settings must be finite and not negative; a good's
  priceSensitivity is at most 10 (above it a small price fall makes households' use explode). The mod checks the
  settings every day and stops with the reasons rather than run on settings it cannot use.
- **Price flicker in congested regions with scarcity: left as it is** (2026-12-06, step 9f). Seen in about a third of the
  random regions with one city loaded for 400 days: a supplier's price steps up and down by about one price step a day
  (a swing of up to 7.6% of the price in seed 8 of the chain regions). It needs both scarcity and congestion (with
  either off it disappears): the scarcity price is the marginal buyer's switch price, a step function of the freight,
  and the freight comes from a traffic solution that is only approximate each day. Tried: 200 solver rounds instead of
  40 (total movement down about a quarter, five times slower); starting each day's traffic from yesterday's (warm start,
  half weight: down about a tenth, some regions worse). Neither is worth its cost, so both were taken out and the
  swing test keeps its tolerance (it checks that swings do not grow). Damping the target would change how every price
  moves, so it was not tried. Open.
- **Visitors to a small town next to a big city** (2026-12-06, step 9f). A 3,000-person town that was the only city near a
  200,000-person metro got about 4,400 visitors a day, more than its people: trips went to the cities in reach whatever
  their size. Decided: home competes with the destinations (`visits.homeWeight`, default 1), for closed cities and for
  the loaded city's trips the mod credits; the rest stay home or leave the region. The town now gets a few dozen a day.
  0 restores step 9e's behaviour.
- **Everything follows the population** (2026-12-06, the user: "tie literally everything to population ... make it so
  that I can set caps to housing, industrial, etc"). In every city with people, other businesses' use of a good now
  follows the population (use per person recorded when the city gets people; `GoodsDynamics.FollowPopulation`); before
  it stayed fixed while people came and went. Goods get `businessUsePerPerson` (any stage). In the sandbox a city is
  its population, its zoning (the caps) and its companies: empty boxes are worked out (use = people x use per person +
  its factories' inputs; capacity = companies x capacity per company; output on day 0 = what its workers can staff).
  Typed figures still work (older maps, the examples, the API); a top-bar button converts a map, keeping the old one
  under "Previous map". Simulator and closed-city estimates only: the loaded city's use is the game's own.
- **Demand makes cities grow** (2026-12-06, the user: "I want this to be like the game, if there's demand, the city
  grows"). Before, a factory opened only where idle workers already lived, a city never started an industry it did not
  have, companies short of workers counted as idle and closed, and closed cities' industry ignored the region's orders.
  Now: new companies need workers who could come (unemployed plus room for newcomers in free and zoned homes, less jobs
  already open; `PeopleDynamics.WorkforceCompanies`), as CS2's demand has a workforce factor; growth is at least
  `economy.minCompanyGrowth` (0.2) companies a period at full demand; a city starts an industrial or office industry
  for a good it uses and nobody in it makes, on free land of the zone (`StartIndustries`; never an extractor, which
  needs a resource); closures count only idle companies out of what is staffed; closed cities' industry counts the
  region's orders (`economy.regionalOrdersCount`, true). Zoning caps everything. The loaded city (the stand-in) gets
  the same rules with local demand only, as CS2 has. The open question on raising the loaded city's industrial demand
  for the region's orders (V-21) is unchanged.
  Found while checking it on the user's map: (1) jobs were counted at what factories made, so an understaffed mill
  showed no open jobs and drew nobody in; jobs are now workplaces, counted at what a factory would make with all its
  workers (`IndustryState.WantedOutput`), as CS2's free workplaces drive residential demand; (2) an understaffed
  factory's output was anchored at what it made on day 0, so it never rose as workers came; its anchor is now what it
  would make fully staffed (`GoodsDynamics.AnchorToStaff`); (3) newcomers from abroad and movers between cities filled
  free homes group by group in id order, so a city short of skilled workers filled up with basic ones; free homes are
  now shared in proportion to each group's movers; (4) companies count as idle by what they would make fully staffed
  (short of buyers), never for lack of workers. On the user's map, City 4 with homes zoned for 15,000 grows from 6,000
  to 15,000 in 300 days and its steel from 2,250 to 5,640 a day; City 8 fills its zoning (7,560) and stops.
  1,800 tests pass (was 1,790).

**Still ruled out:**
- shipping actual goods between saves;
- moving actual citizens between saves;
- editing a save file outside the game;
- faking the demand bar;
- writing to the city's money without a verified hook.

## Defaults to start from

All of these become settings in step 2; change any of them in the sandbox.

| Setting | Default |
|---|---|
| Period | one in-game day played |
| Price step | at most 2% of the producer price per period |
| Link capacity per day | road 1,000; rail 3,000; ship 8,000 (per link, editable per link) |
| Congestion curve | +15% freight at capacity, rising with the 4th power of use/capacity, at most 4× normal freight |
| Scarcity | +25% of the producer price per 100% overload, at most +100% |
| Catch-up caps | 15% of an industry's companies and 10% of households per load, over 3 in-game days |
| Commuting distance | up to 60 km |
| Arrivals from abroad | a small fixed rate per period, as in the current simulator |
| Tariff | one percentage for the region, on world imports only |
| Goods | steel to start; a handful of main goods in step 8 |
