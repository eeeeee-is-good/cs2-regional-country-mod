# CLAUDE.md: CS2 Regional/Country Mod

One developer, working with Claude Code. The mod connects Cities: Skylines II cities into a region or country through
trade and migration. It must **react to the player's decisions** and **stay stable** (the economy never spirals or
dies because of the mod).

## Read first
- [docs/PLAN.md](docs/PLAN.md): what we're building, what was cut, the steps, the decisions. It wins over older docs.
- [docs/ASSUMPTIONS.md](docs/ASSUMPTIONS.md): which game APIs are verified (`V-xx` rows). It becomes
  `docs/GAME_HOOKS.md` in plan step 1.
- Older research and plans (the research log, ARCHITECTURE.md, PROTOTYPE_PLAN.md, ECONOMIC_MODEL_PLAN.md) are
  background only. Read targeted sections (grep the heading); never load the whole 42k-word research log.

## Code
- Engine, simulator, store, sandbox and tests are pure .NET:
  - no reference to `Game.*`, `Colossal.*`, Unity or Harmony;
  - no clock reads;
  - no unseeded randomness;
  - stable iteration order.
- `CS2Integration/` is the only code that touches the game.

## Game API rule
- Before using a game type or method, confirm it against the installed build (decompile), record it in its `V-xx` row
  with the build, and cite the `V-xx` in a code comment. Class names from the research are leads, not facts.
- If a hook can't be verified, the feature only shows information and changes nothing. Never guess signatures. Never
  use a global price edit in place of a city-local hook.

## Safety
- Never modify, move or overwrite a save file outside the game. Test only on disposable copies kept outside Git, with
  checksums in `testlogs/`. Never commit saves, large binaries or telemetry.
- Game effects happen only in the loaded city, through game systems. Each needs:
  - a maximum size;
  - gradual application;
  - a log entry;
  - an off switch in the settings;
  - to turn itself off when a check fails.
- Catch-up at load is allowed only as companies leaving and households moving out, capped per load. Buildings are
  never deleted.
- Still ruled out:
  - shipping actual goods or moving actual citizens between saves;
  - editing a closed save;
  - faking the demand bar;
  - writing to city money without a verified hook.
- Label modeled numbers as estimates in the UI and logs.
- Third-party plugins and MCP servers are untrusted: read them before installing.
- Test in the game only through the shared test queue (global CLAUDE.md). Never start or close the game yourself.

## Testing
- Every commit: `dotnet build Regions.sln` and `dotnet test Regions.sln` pass (.NET 8, pinned by `global.json`).
- Model changes need a test of the rule they touch. The stability tests (random regions, many periods) must keep
  passing.
- Game-side changes need a queued test on a disposable save, recorded in `testlogs/`: game build, mod version, save
  checksum, steps, result. Compiling is not evidence that something works in the game.

## Workflow
- Short feature branches with minimal diffs; merge to `main` with `--no-ff` once tests pass.
- After each task, report:
  - files changed and why;
  - the actual build and test output;
  - game APIs used, with `V-xx` and the build;
  - claims still unverified;
  - how to undo.
