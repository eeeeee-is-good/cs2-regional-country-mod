# RegionStore: the region folder

A region is one folder of plain JSON files, outside any save (`RegionFolder.cs`):

```text
<region folder>/
  region.json            the region: cities, links, world connections, settings (RegionManifest)
  cities/<cityId>.json   each city's latest figures (CitySnapshot), replaced when the city publishes
  signals.json           applied prices per city and good (SignalState), one region period at a time
  clock.json             the region's day and which city is loaded (RegionClock)
  estimates/<cityId>.json  the mod's estimate of each city as it is now (CityModel); closed cities move on here
```

`RegionFolder` implements `IRegionStorage`, so a `PlaySession` runs on it exactly as on `MemoryRegionStorage`.

## Rules

- **Never touches saves.** Nothing outside the folder is read or written.
- **Safe writes.** Every file is written to `<file>.tmp` first, then moved over the target, so a crash never leaves half a file.
- **Newer only.** `WriteCity` accepts a snapshot only for a city in `region.json`, and only with a higher `seq` than the one saved. Loading an older save can never overwrite newer figures.
- **Clear errors.** A file that isn't valid JSON, has unknown properties, or holds a different city than its name says is reported with its path (`RegionFolderException`).
- `Create` refuses a folder that already has files in it.

## Use

```csharp
var folder = RegionFolder.Create(path, manifest);      // or RegionFolder.Open(path)
folder.WriteCity(snapshot);                             // when a city is saved
var state = folder.LoadState();                         // region + latest city figures, for the engine
var next = folder.AdvancePeriod(active: loadedCities);
```

The project targets net8.0 because it uses System.Text.Json, which is not yet verified to load inside the game (V-03 in [docs/GAME_HOOKS.md](../docs/GAME_HOOKS.md)). The mod will need it in plan step 4.
