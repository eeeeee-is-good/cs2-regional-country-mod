# Game hooks: what the mod needs from Cities: Skylines II

Every game type, method or behaviour the mod relies on has a row here. Rows start as **leads** from a community
decompile of v1.6.2f1 (research log, now in [archive/](archive/)) and stay unconfirmed until checked against the
**installed** game: read the decompiled code first, then one queued test on a disposable copy of a save.

- Code may use a hook only once its row says `verified`, with the build and the evidence. Cite the `V-xx` in a code comment.
- If a hook cannot be verified, the feature only shows information and changes nothing ([PLAN.md](PLAN.md) "Game checks").
- Status values: `open` · `partly verified (what is confirmed; what still needs a runtime check)` · `verified (build, date, evidence)` · `false (what is actually true)`.
- Rows the simplified plan no longer needs (V-09, V-19, V-20, V-22, V-25 to V-28, V-30 to V-32) are in [archive/ASSUMPTIONS.md](archive/ASSUMPTIONS.md).

## Installed environment (checked 2026-11-06)

| Item | Value | Source |
|---|---|---|
| Game | **1.6.2f1 (767.21d1) [6300.26419]**, Steam build id 25127643 | `Player.log` "Game version", `appmanifest_949230.acf` |
| Unity engine | 2022.3.71f1 | `Player.log` |
| Modding toolchain | Installed. `Mod.props`: `TargetFramework net48`, `LangVersion 9.0`. Entities 1.3.10 source generators present. .NET Framework 4.8 reference assemblies present. | `%CSII_TOOLPATH%` |
| Toolchain Unity project | 2022.3.62f2, older than the engine. Probably harmless for code-only mods; update it from the game's Options > Modding if a build or post-process fails. | `UnityModsProject/ProjectSettings/ProjectVersion.txt` |
| Paths | Managed DLLs: `…\steamapps\common\Cities Skylines II\Cities2_Data\Managed`. User data: `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II`. Local mods: `<user data>\Mods`. | `CSII_*` user environment variables |
| Mods active in the last session | Many, including Harmony-based ones, Move It, and mods that change statistics profiles (RWH, Time2Work and others under `ModsData/`). The user's own local mods (EconomyObserver, RoadSignGenerator) build and load. | `Logs/Modding.log`, `ModsData/` |

**Consequence for in-game tests:** use a playset with only this mod enabled, or record every active mod in `testlogs/`. Mods such as RWH or Time2Work change what the game's statistics mean.

## Setup

| ID | Needed for | Assumption | Status |
|---|---|---|---|
| V-01 | everything | Installed CS2 build matches the 1.6.2f1 research baseline, or the differences are known [R-14] | **verified** (1.6.2f1 (767.21d1), 2026-11-06, `Player.log`). Matches the baseline. Steam can update the game at any time: re-check this line before every L3 run (log §21.5). |
| V-02 | the mod can use the engine library | Mods built with the official toolchain target .NET Framework 4.8 / Unity Mono and can reference a `netstandard2.0` library DLL shipped beside the mod | **partly verified** (1.6.2f1, 2026-11-06). Confirmed: the toolchain targets `net48`; the game's `Managed/` has Mono `mscorlib` 4.0.0.0 (file 4.6.57) and a `netstandard.dll` 2.1.0.0 facade, so `netstandard2.0` references should resolve. Not yet seen at runtime: no netstandard mod was loaded in the last session. **Runtime check in B1:** the skeleton mod ships `Regions.Contracts.dll` and logs a Contracts type. |
| V-03 | the mod reads and writes region files | A JSON serializer is safely loadable in-game (Newtonsoft bundled? `Colossal.Json`?) without version conflicts with other mods | **partly verified** (1.6.2f1, 2026-11-06). Confirmed: the game ships **Newtonsoft.Json 13.0.2** (assembly 13.0.0.0) in `Managed/`, and its own `Colossal.Json` (in `Colossal.Core.dll`). System.Text.Json is **not** shipped. Plan: reference the game's Newtonsoft with `Private=false` and ship no copy, so this mod adds no version conflict. Newtonsoft writes `100.0` where System.Text.Json writes `100`, and indents with CRLF on Windows; the exporter must write LF (Contracts rule 1). Number formatting is fine: files are hashed as written, and comparisons use a tolerance (rule 7). **Runtime check in B1:** round-trip a `CitySnapshot` and validate the output on the engine side. |
| V-04 | the region folder | A writable per-user folder exists for external region state (e.g. `ModsData/`) and normal file IO from a mod works there | **partly verified** (1.6.2f1, 2026-11-06). Confirmed: `Colossal.PSI.Environment.EnvPath.kUserDataPath` is the user data folder, and `<user data>/ModsData/<ModName>/` is used by 22 installed mods on this machine. Proposed region root: `ModsData/Regions/<regionId>/`. **Runtime check in B1:** write, rename and read back a file there. macOS and Linux are untested. |
| V-05 | load and save signals | Lifecycle: `IMod.OnLoad(UpdateSystem)` / `OnDispose()`; systems can be registered in a chosen update phase; a reliable "city loaded" and "save completed" signal exists [§3.6] | **verified (signatures)** (1.6.2f1 decompile, 2026-11-06). `Game.Modding.IMod` is exactly `void OnLoad(UpdateSystem)` and `void OnDispose()`. `UpdateSystem` has `UpdateAt/UpdateBefore/UpdateAfter(SystemUpdatePhase)`; phases include `GameSimulation`, `PostSimulation`, `UIUpdate`, `Serialize`, `Deserialize`. City loaded: override `GameSystemBase.OnGameLoadingComplete(Purpose, GameMode)`, or the event `GameManager.onGameLoadingComplete`. Save completed: `GameManager.Save(...)` raises `onGameSaveLoad(saveName, previewUri, start: true, success: true)` before writing, and `onGameSaveLoad(saveName, previewUri, start: false, saveSuccess)` after the save package is written. **Runtime check in B1:** whether `onGameSaveLoad` also fires on load (its name suggests so); the exporter should react only to `start == false && success` while a city is loaded. |
| V-29 | tools used to read the game code | Third-party tooling (CitiesSkylinesModding agents-plugins, unity-devtools, coherent-gameface, both CS2 MCP servers) works with the retail build and is safe to run. **Read the code before installing.** [§28.1] | open. **Decision 2026-11-06:** none of the listed tools are installed for this project. Already present on the developer's machine, not installed by this project and **not code-reviewed**: an ILSpy MCP server and a "cities2" MCP server (wiki corpus and project tools). The ILSpy server was used read-only to decompile game DLLs for V-05. Rule until reviewed: read-only decompilation only; nothing that drives the game or writes into the game, `Mods/` or a save. |

## Reading a city (plan steps 4-5)

| ID | Needed for | Assumption | Status |
|---|---|---|---|
| V-06 | which outside connections a city has | Placed transport OCs are queryable by tag `Game.Objects.OutsideConnection`; mode comes from `OutsideConnectionData.m_Type`, a flags enum `Road=1, Train=2, Air=4, Ship=0x10` [§3.1] | open |
| V-07 | telling utility connections apart | Utility OCs (`ElectricityOutsideConnection`, `WaterPipeOutsideConnection`) have a different component shape and need separate queries [§3.1] | open |
| V-08 | stable connection keys across saves | An OC's world position, type and network attachment give a fingerprint that is stable across save/reload and identifies the same gate after nearby road edits [R-01] | open |
| V-10 | names of goods | Resource identifiers (36 resources) and units, including the exact name of the prototype resource (e.g. Steel) | open |
| V-11 | production and use per good | `CityProductionStatisticSystem` production counters are usable after smoothing; per-consumer **consumption categories are incomplete**, so they are not ground truth [§14.3] | open |
| V-12 | how long to measure | Companies update over `UpdateFrame` (256 per game day), so any instant read is a partial observation and needs a window [§14.3] | open |
| V-13 | company counts per good | Company count per resource, and producer company identity, can be queried cheaply | open |
| V-14 | reading changes nothing in the game | Periodic aggregate reads do not perturb the simulation (G00 shadow equivalence) and have acceptable cost on a large city | open |
| V-15 | what the mod keeps in a save | Mod state persists via `ISerializable`/`IDefaultSerializable`; saves still load after the mod is removed; mod-owned marker entities may linger across city loads unless cleaned [§3.6] | open |
| V-16 | checking a test save is untouched | The save file for the current city can be located and hashed, so the "closed save is byte-identical" test can run [§8A] | open |

## Effects (plan step 6)

| ID | Needed for | Assumption | Status |
|---|---|---|---|
| V-17 | trade: what one city pays for imports | A **resource-scoped, city-local** import/input-cost path exists that native companies actually use and that can be modified without a global price edit [R-03, §16.7]. The Adwozo price-getter postfixes are a precedent; their signatures have since changed. | open |
| V-18 | which game systems can be patched | Which relevant systems are Burst-compiled, and therefore not Harmony-patchable [R-11] | open |
| V-21 | catch-up growth: raising real demand | `CommercialDemandSystem`/`IndustrialDemandSystem` compute per-resource company demand; `ZoneSpawnSystem` uses it [§14.4] | open |
| V-23 | migration and catch-up: household moves | Completed household move-in/move-out events are observable; a `MovingAway` tag alone is not completion [§26.8] | open |
| V-24 | commuting: extra traffic at a connection | Commuter/tourist spawning can be modulated per gate [R-07] | open |
| V-33 | migration: limiting how many people move in | Immigration into one city can be limited by a mod (a rate or a cap) without breaking the game's own migration | open |
| V-34 | catch-up: companies leave | A company can be made to leave its building, ideally through the game's own "company moves away" path, without deleting the building; the building then stands empty | open |
| V-35 | catch-up: households move out | Households can be made to move out without deleting their homes, and the move-out can be confirmed (see V-23) | open |
| V-36 | trade: what one city's exports sell for | One city's export sale price for a resource can be set locally (the export side of V-17), without a global price edit | open |
