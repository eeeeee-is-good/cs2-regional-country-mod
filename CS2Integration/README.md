# CS2Integration (the game mod)

The only code that touches Cities: Skylines II (CLAUDE.md "Code"). Plan step 11 keeps it **read only**: no Harmony, no
ECS, money or stock writes, nothing stored in saves. Every game API it uses is checked against the installed build
(1.7.0f1) and cited with its `V-xx` row in [docs/GAME_HOOKS.md](../docs/GAME_HOOKS.md).

It is **not** part of `Regions.sln`: building it needs the game and the official modding toolchain.

## What it does (step 11)

- **Reads the loaded city** once a game day and when it is saved (`CityReader`, `CityReaderSystem`): population, citizens
  by education level, workers and unemployment, homes (households, by density) and free homes, the game's demand bars,
  tourists, and for each good: production and use per day (by companies, households, city services, industry's office
  goods, level-ups), net trade, producer companies, what they make with the workers they have, workers, and shops.
  Everything comes from the game's own counting systems, read on the main thread; nothing is scheduled or written.
- **Writes the city's figures after a save** (`ReadingWriter`), only under
  `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\Regions\_readings\`:
  - `<city>.snapshot.json`: a `CitySnapshot` (Contracts), `seq` + 1 each time. No region exists yet (step 12), so the
    city's id is its name made safe for a file name. People are reported by the game's five education levels; homes
    and zoned land are left unknown (the game counts homes in households, not people).
  - `<city>.reading.json`: everything read, for checking against the game and calibrating the closed-city model.
- **Logs** to `Logs\RegionsCS2Integration.log`: the startup checks (`[V-02]` to `[V-05]`), a `[read]` line per game day and
  save, and a `[write]` line per file written. Errors never pop up in the game.
- **Test commands** for the shared harness (`TestHarnessCommands`): `regions-read` logs what was read (`QA ...` lines);
  `regions-write` writes the files as a save does and copies them into the harness's out folder.

## Connecting cities (step 12)

- **Outside connections and prices.** Each reading also has the city's transport outside connections (highway, railway,
  harbour, airport; utility connections left out), each with a key that stays the same across saves (its mode and its
  position rounded to 10 m, V-08), and each good's fixed price, weight and flags (V-10). The city's file lists the
  connections; the region's links name them by key.
- **Making a region** is done in the sandbox (RegionsPlayground README, "Real cities"): it lists the cities the mod has
  read, makes a map of the ones you pick, and saves `ModsData/Regions/<region>/region.json` with the cities, the links
  between their connections and the settings (the game's goods and prices).
- **In the game,** on each reading the mod looks for a region whose file lists the loaded city's name (`saveRef`). When
  it finds one, it publishes the city's figures to `<region>/cities/<cityId>.json` after each save (seq + 1), reads
  the other cities' latest figures, and works out with the real engine what the region means for the city: its
  neighbours, and for each good it uses, the cheapest source and the world's price. That is written to
  `<region>/views/<cityId>.json` and shown in the **Region** panel (button at the top left of the game). Information
  only: nothing is changed in the game.
- More test commands: `regions-view` logs the panel's figures (`QA region`, `QA neighbour`, `QA goodview` lines) and
  saves them into the harness's out folder; `regions-panel open|close` opens or closes the panel.

## Build, deploy, test

Only the shared test queue deploys and runs the mod (global CLAUDE.md). Never build into the Mods folder by hand while
the queue may be running.

```powershell
# Compile only, nothing deployed (the project guard switches off the post-processor and deploy; -p:NeedBuild=false alone still deploys):
dotnet build CS2Integration\CS2Integration.csproj -c Release -p:RegionsCompileOnly=true -p:OutDir=$env:TEMP\regions-cs2build\
# The step 11 test: builds and deploys through the queue, loads a disposable copy of a save, reads, writes, saves, reloads:
python "$HOME\Documents\CS2 Road Sign Generator\CS2TestHarness\qa\qa.py" run CS2Integration\tests\step11.json
```

The test loads `Pittman Center 5`, saves a **new** copy (`Regions step 11 test`) and works only on copies after that;
the original is never saved (its checksum is recorded before and after in `testlogs/`). To remove the mod, delete
`Mods\RegionsCS2Integration` and `ModsData\Regions`.
