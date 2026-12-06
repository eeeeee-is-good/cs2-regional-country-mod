# Regions Sandbox

A map-based playground for the regional engine. Build a region of cities, connect them by road, rail and ship, set production and the import tariff, and watch what steel costs in each city and why. Every number comes from the real engine (`RegionalEngine`). Nothing here touches Cities: Skylines II.

## Start it

From the repository folder:

```bash
dotnet run --project RegionsPlayground
```

Then open <http://localhost:5280> in your browser. Stop it with Ctrl+C in the terminal. It only listens on your own machine.

## Play

| Tool | Key | What it does |
|---|---|---|
| Move / select | V | Click a city to see its steel price and edit it; drag it to move it. Click a link to edit it. |
| + City | C | Click empty space to place a city. |
| Road / Rail / Ship | R / T / S | Click one city, then another, to connect them. |
| Delete | X | Click a city or link to remove it. Delete or Backspace removes the current selection. |

- **On the map:** each city shows the cheapest delivered steel price, from green (as cheap as local production) to red (as expensive as the world market or worse). Producing cities show "makes steel".
- **Selecting a city** highlights the winning supply route and animates goods along it. The side panel breaks every offer down into producer price, scarcity, freight and customs, or gives the reason it was excluded.
- **Links you draw** follow the map distance as you drag cities. Type a distance to fix it instead.
- **Showing** (top right) picks which good the map, the panels and the Play chart show.
- **Settings** (bottom of the side panel) lists every number of the model: goods (prices, modes, price sensitivity), industries (capacity per company, jobs per unit by people group), people groups, transport costs, import tariffs, scarcity pricing, the price step, and how businesses, households and people react. Add or remove goods, industries and groups with **+ Add** and **Remove**. Renaming a good's id updates everything that refers to it. A bad number is reported in the red box above the map.
- **Cities** report figures per good: output, local use, capacity and companies. Pick a good at the top, select a city and tick "Makes or uses …".
- **Congestion** (on by default; "Congestion" in the settings): every link and world connection has a capacity per day (per mode in "Transport costs", or per link in the link editor; a world connection's in the city editor). Freight rises the busier it is, up to a ceiling. Busy links and world connections turn red, with goods per day and capacity on their label. A price breakdown shows congestion in purple, and a city whose routes are full buys from more than one place (the steel panel says how much from each).
  - **Try this:** load G02, set Carford's use to 3000, Ironvale's output and capacity to 10000, and the road to 200 km. The road fills to about 1,500 a day of its 1,000, congestion adds about 17, and Carford buys half from Ironvale and half from the world, at about the world's price.
- **Supply and demand** (on by default; "Scarcity pricing" in the settings):
  - A producer sells its spare steel at the normal price. When the cities leaning on it need more, its price climbs (default +25% of the price per 100% overload, at most +100%), until buyers would rather import or buy elsewhere.
  - An overloaded producer's map tag shows "sells at …".
  - Selecting a producer shows **its supply and demand chart**: the supply curve, each buyer's demand step at the price where it would switch, and the price where they meet. A table lists who buys, who is on the edge and who goes elsewhere.
  - Selecting a consumer shows how much steel it needs. The orange part of a price bar is the scarcity premium.
  - **Try this:** load G03. Ironvale has 300 spare and Carford needs 500, so Ironvale's price rises to the world ceiling (Carford pays 140). Raise Ironvale's output to 1150 and the price drops to 136.78. Lower Carford's use to 300 and it falls to 134.
- **Play** (simulation panel) plays the region the way it will run in the game (`PlaySession`):
  - **Start from this map** begins day 0. Every city gets a "save" built from its figures and the people groups' default populations.
  - **Load** a city and **Play days**. Only one city is loaded. It is played by a stand-in for the game that behaves like unmodded CS2: imports cost the world price, exports fetch the producer price, and people arrive from outside whenever there are jobs and homes. The mod runs alongside: each day it prices every city (the loaded one from its live figures, the closed ones from its estimates), sets the loaded city's import and export prices to the region's, and moves the closed cities on.
  - **Mod effects** (in the settings) switch each effect on or off, and bound how far it may move a price. Switch one off to see the unmodded game for that part: for example, in G01 loaded Carford pays 140 (the region's price, with freight) with imports on, and 128 (the game's own price) with them off.
  - **Save** writes the loaded city's save and publishes its figures. **Save and switch** saves, closes and loads another city. **Save and close** leaves nothing loaded.
  - **Make a change now** scales the world price of the shown good, one city's capacity and use of it, and that city's land zoned for homes and its zoned industrial space. A change to the loaded city happens in the game; a change to a closed city goes into the mod's estimate.
  - The chart shows the shown good per day: solid while a city is loaded, dashed while closed (an estimate). Yellow lines mark saves, switches and changes.
  - **People** are a pool for the whole region. The loaded city can only take in what the region has to spare: migrants from linked cities with higher unemployment, and a small trickle from abroad ("Immigration limit" in Mod effects; off = people arrive from nowhere, as unmodded). Newcomers leave the linked city's estimate; people who leave the loaded city move to linked cities with free homes, or out of the region. Workers commute between the loaded city and closed cities within commuting distance, and their trips count as traffic on the link. The Play status shows the region's population and the loaded city's newcomers from, and leavers to, outside the region.
  - **Population, homes and zoning** (step 9b): each city can set its **Population** (split across the people groups like their default populations), **Homes** and land **Zoned for homes** (empty = the defaults: the groups' populations, 1.05 homes per person, 1.2 zoned per home). The map shows each city's population (during a play run, the population now). Every city has local jobs (shops and services) that follow its people. Homes are built where jobs are open and few homes are free, at most 0.3% a period, and never beyond the zoned land; a closed city never zones by itself. **Make a change now** can zone more land for homes and more industrial space (room for new companies, which still need idle workers). A factory needs workers: it makes at most the share of its capacity the city can staff (people plus commuters in). People who leave for lack of work leave their local jobs behind, so a city whose industry dies shrinks and then holds; at most 1% of a group leaves a closed city per period. The city panel warns when its industries need far more workers than it has people. The chart can show **Homes** and **Land zoned for homes**.
    - **Try this:** on an empty map add Steeltown making steel 10000 a day (capacity 10000, 33 companies, use 100) and Village using 200, joined by an 80 km road. The panel warns that the steel mill needs about 20,000 workers for 6,000 people. Start, load Village and play 120 days: Steeltown, closed, falls to about 3,550 people as its mill shrinks to the 300 a day it can sell, and then holds (it used to empty out).
    - **Try this:** Ironvale making steel 3000 a day (capacity 3000, 10 companies, use 500) and Carford using 2000, joined by a 100 km rail line. Load Ironvale and play 120 days: it can staff only 2,400 a day, and homes fill its zoned land (7,560). Make a change: zoned homes +50, zoned industrial space +50. Play 200 days: Ironvale grows to about 10,000 people and makes 3,000 a day; Carford, closed, loses people to it (down to about 2,500).
  - **Catch-up on load:** while a city is closed, the mod keeps estimating it. When you load it, its save is compared with that estimate, and it catches up within limits: companies leave an industry that shrank (at most 15% per load, at least one), households move out of a city that lost people (at most 10%), both over the first 3 days, with buildings and homes left standing empty; an industry that grew gets raised demand, and the game opens companies itself if there is room and staff. What is left is caught up on later loads. Under the city list, the panel says what loading that city would do now, and the event list records what it did.
  - **Try this:** load G01, start, load Ironvale, play 10 days. Make a change: world +50. Play 40 days: closed Carford's price climbs 2 a day to 204. Switch to Carford and play on.
- **Supply chains** ("chains" example): industries use up other goods ("Goods used up per unit made" in the settings: a food plant uses grain, a steel mill uses ore). Those inputs count as use in the city, and their price sets the industry's margin: a dearer input makes it produce less, which spreads down the chain. World goods can come in through any port a city can reach. A producer whose surplus finds no buyer exports it when the world pays more than usual, and otherwise makes only what the region buys.
- **Load an example** opens the built-in scenarios (G01–G04, G10, corridor, chains). Your current map is kept in the browser between visits. **Export** and **Import** save it to a file. Maps saved before settings existed (steel only) are converted when opened.

## How it works

`Playground.cs` turns the map into a real `RegionState`: one synthetic city per map city, one transport gate per mode it uses, and one snapshot each. It then calls `LandedCostEngine.Quote` and `Markets`. **Play** posts the map once to `/api/play` ("start"), and from then on the whole play world (the mod's region data and the game's saves) with each action; the server keeps no state. A play session on a real region folder gives the same days (`RegionFolderSessionTests`). `Tests/Scenarios.Tests/PlaygroundTests.cs` checks that the sandbox gives exactly the engine's prices for every built-in scenario.

A city's spare is its output minus its local use, capped by capacity when known; a city whose output or use is left empty (unknown) does not sell. Scarcity pricing follows the rule in [Contracts/README.md](../Contracts/README.md) "How a price is worked out".
