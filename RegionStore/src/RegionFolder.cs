using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;

namespace Regions.Store;

/// <summary>
/// A region kept as plain files in one folder, outside any save:
/// <code>
///   region.json            RegionManifest: cities, links, world connections, settings
///   cities/&lt;cityId&gt;.json  each city's latest CitySnapshot, replaced when the city publishes
///   signals.json           applied prices per city and good (SignalState)
///   clock.json             the region's day, and which city is loaded (RegionClock)
///   estimates/&lt;id&gt;.json  the mod's own estimate of each city as it is now (CityModel)
/// </code>
/// Every write goes to a temporary file first and then replaces the target, so a crash never leaves half a file.
/// This class never reads or writes anything outside the folder, and never touches a save.
/// </summary>
public sealed class RegionFolder : IRegionStorage
{
    private RegionFolder(string root) => Root = Path.GetFullPath(root);

    public string Root { get; }
    public string RegionPath => Path.Combine(Root, "region.json");
    public string CitiesDirectory => Path.Combine(Root, "cities");
    public string CityPath(string cityId) => Path.Combine(CitiesDirectory, cityId + ".json");
    public string SignalsPath => Path.Combine(Root, "signals.json");
    public string ClockPath => Path.Combine(Root, "clock.json");
    public string EstimatePath(string cityId) => Path.Combine(Root, "estimates", cityId + ".json");

    /// <summary>Creates a new region folder. Refuses a folder that already has files in it: nothing is overwritten.</summary>
    public static RegionFolder Create(string root, RegionManifest manifest)
    {
        var folder = new RegionFolder(root);
        if (Directory.Exists(folder.Root) && Directory.EnumerateFileSystemEntries(folder.Root).Any())
            throw new RegionFolderException($"{folder.Root} already exists and is not empty. Choose a new folder.");
        Directory.CreateDirectory(folder.CitiesDirectory);
        folder.WriteRegion(manifest);
        return folder;
    }

    public static RegionFolder Open(string root)
    {
        var folder = new RegionFolder(root);
        if (!File.Exists(folder.RegionPath)) throw new RegionFolderException($"not a region folder (no region.json): {folder.Root}");
        return folder;
    }

    public RegionManifest ReadRegion() => Read<RegionManifest>(RegionPath);

    public void WriteRegion(RegionManifest manifest) => AtomicWrite(RegionPath, RegionJson.ToBytes(manifest));

    /// <summary>Each city's latest snapshot, in city id order. Cities that have never published are left out.</summary>
    IReadOnlyList<CitySnapshot> IRegionStorage.ReadCities() => ReadCities();

    public List<CitySnapshot> ReadCities()
    {
        if (!Directory.Exists(CitiesDirectory)) return new List<CitySnapshot>();
        var snapshots = new List<CitySnapshot>();
        foreach (var file in Directory.GetFiles(CitiesDirectory, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            var s = Read<CitySnapshot>(file);
            if (!string.Equals(Path.GetFileNameWithoutExtension(file), s.CityId, StringComparison.Ordinal))
                throw new RegionFolderException($"{file}: holds city '{s.CityId}', but the file name says otherwise");
            snapshots.Add(s);
        }
        return snapshots;
    }

    /// <summary>
    /// Saves a city's new snapshot, replacing its previous one. The city must be in region.json, and the new snapshot must
    /// be newer (a higher Seq) than the one on disk, so loading an older save can never overwrite newer figures.
    /// </summary>
    public void WriteCity(CitySnapshot snapshot)
    {
        var region = ReadRegion();
        if (!region.Cities.Any(c => string.Equals(c.CityId, snapshot.CityId, StringComparison.Ordinal)))
            throw new RegionFolderException($"city '{snapshot.CityId}' is not in region.json");
        var path = CityPath(snapshot.CityId);
        if (File.Exists(path))
        {
            var current = Read<CitySnapshot>(path);
            if (snapshot.Seq <= current.Seq)
                throw new RegionFolderException($"city '{snapshot.CityId}': seq {snapshot.Seq} is not newer than the saved {current.Seq}");
        }
        Directory.CreateDirectory(CitiesDirectory);
        AtomicWrite(path, RegionJson.ToBytes(snapshot));
    }

    /// <summary>The region and every city's latest snapshot, ready for the engine.</summary>
    public RegionState LoadState() => new(ReadRegion(), ReadCities());

    /// <summary>The applied prices, or null before the first period.</summary>
    public SignalState? ReadSignals() => File.Exists(SignalsPath) ? Read<SignalState>(SignalsPath) : null;

    public void WriteSignals(SignalState signals) => AtomicWrite(SignalsPath, RegionJson.ToBytes(signals));

    /// <summary>The region's clock; day 0 with nothing loaded before the first session.</summary>
    public RegionClock ReadClock() => File.Exists(ClockPath) ? Read<RegionClock>(ClockPath) : new RegionClock();

    public void WriteClock(RegionClock clock) => AtomicWrite(ClockPath, RegionJson.ToBytes(clock));

    public CityModel? ReadEstimate(string cityId) => File.Exists(EstimatePath(cityId)) ? Read<CityModel>(EstimatePath(cityId)) : null;

    public void WriteEstimate(CityModel city)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(EstimatePath(city.CityId))!);
        AtomicWrite(EstimatePath(city.CityId), RegionJson.ToBytes(city));
    }

    /// <summary>
    /// Moves the region on one period: every active city's applied prices step toward the current targets; inactive
    /// cities stay frozen. Saved safely. The same files and previous state always give the same result.
    /// </summary>
    public SignalState AdvancePeriod(ISet<string>? active = null)
    {
        var next = SignalPlanner.Step(ReadSignals(), LoadState(), new LandedCostEngine(), active);
        WriteSignals(next);
        return next;
    }

    private static T Read<T>(string path)
    {
        try { return RegionJson.FromBytes<T>(File.ReadAllBytes(path)); }
        catch (JsonException ex) { throw new RegionFolderException($"{path}: not a valid file ({ex.Message})"); }
    }

    /// <summary>Writes a temporary file next to the target, then moves it over the target.</summary>
    internal static void AtomicWrite(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>The JSON settings for every region file: camelCase names, enums as names, explicit nulls, indented,
/// UTF-8 without BOM, LF line endings. Unknown properties are rejected so typos show up.</summary>
public static class RegionJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false) },
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static byte[] ToBytes<T>(T value) =>
        Utf8NoBom.GetBytes(JsonSerializer.Serialize(value, Options).Replace("\r\n", "\n") + "\n");

    public static T FromBytes<T>(byte[] bytes) =>
        JsonSerializer.Deserialize<T>(bytes, Options) ?? throw new JsonException("document is null");
}

public sealed class RegionFolderException : Exception
{
    public RegionFolderException(string message) : base(message) { }
}
