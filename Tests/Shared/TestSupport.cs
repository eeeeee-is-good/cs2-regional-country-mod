using System.Text.Json;
using System.Text.Json.Nodes;

namespace Regions.Contracts.Tests;

/// <summary>Test helpers over the region file JSON settings (Regions.Store.RegionJson).</summary>
public static class ContractJson
{
    public static readonly JsonSerializerOptions Options = Regions.Store.RegionJson.Options;

    public static JsonNode ToNode<T>(T value) =>
        JsonNode.Parse(JsonSerializer.Serialize(value, Options))!;
}

public static class Repo
{
    public static readonly string Root = FindRoot();

    public static string Path(params string[] parts) => System.IO.Path.Combine([Root, .. parts]);

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(System.IO.Path.Combine(dir.FullName, "CLAUDE.md")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root (CLAUDE.md) not found");
    }
}
