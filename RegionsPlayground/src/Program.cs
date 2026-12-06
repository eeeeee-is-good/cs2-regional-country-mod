using System.Text.Json.Serialization;
using Regions.Playground;
using Regions.Simulator;

var builder = WebApplication.CreateBuilder(args);
// Step 9f: the play world goes to the browser and back; its sorted dictionaries keep their ordinal order.
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.Converters.Add(new Regions.Store.OrdinalSortedDictionaryConverter());
});
var app = builder.Build();

// Local only: the sandbox has no authentication and is meant for the developer's own machine.
// A --urls argument (or ASPNETCORE_URLS) picks another address, for example to run a second copy beside this one.
if (app.Urls.Count == 0 && string.IsNullOrEmpty(app.Configuration["urls"]) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
    app.Urls.Add("http://localhost:5280");

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/scenarios", () => Scenarios.All.Select(e => new { e.Name, e.Description }));
app.MapGet("/api/scenarios/{name}", (string name) =>
{
    try { return Results.Ok(Playground.FromScenario(Scenarios.Build(name))); }
    catch (ArgumentException ex) { return Results.NotFound(ex.Message); }
});
app.MapGet("/api/empty", () => Playground.Empty());
app.MapPost("/api/analyze", (PlaygroundModel model) => Playground.Analyze(model));
app.MapPost("/api/play", (PlayRequest request) => Playground.Play(request));

// Step 12: real cities. The mod writes what it reads in the game; the sandbox makes the region file the mod reads.
app.MapGet("/api/game/cities", () => new { folder = GameBridge.Readings, cities = GameBridge.Cities() });
app.MapGet("/api/game/regions", () => GameBridge.Regions());
app.MapPost("/api/game/new-region", (List<string> ids) =>
{
    try { return Results.Ok(GameBridge.NewRegion(ids)); }
    catch (Exception ex) when (ex is ArgumentException or IOException or System.Text.Json.JsonException or Regions.Store.RegionFolderException) { return Results.BadRequest(ex.Message); }
});
app.MapGet("/api/game/region/{id}", (string id) =>
{
    try { return Results.Ok(GameBridge.OpenRegion(id)); }
    catch (Exception ex) when (ex is ArgumentException or IOException or System.Text.Json.JsonException or Regions.Store.RegionFolderException) { return Results.BadRequest(ex.Message); }
});
app.MapPost("/api/game/save-region", (SaveRegionRequest request) =>
{
    try
    {
        var (folder, problems) = GameBridge.SaveRegion(request.RegionId, request.Model);
        return Results.Ok(new { folder, problems });
    }
    catch (Exception ex) when (ex is IOException or Regions.Store.RegionFolderException or ArgumentException) { return Results.Ok(new { folder = "", problems = new[] { ex.Message } }); }
});

app.Lifetime.ApplicationStarted.Register(() =>
    Console.WriteLine($"Regions Sandbox is running. Open {string.Join(", ", app.Urls)} in your browser. Press Ctrl+C to stop."));

app.Run();

public sealed class SaveRegionRequest
{
    public string RegionId { get; set; } = "";
    public PlaygroundModel Model { get; set; } = new();
}

/// <summary>Exposed for tests.</summary>
public partial class Program { }
