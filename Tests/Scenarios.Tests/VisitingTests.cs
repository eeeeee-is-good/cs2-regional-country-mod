using Regions.Contracts;
using Regions.Engine;
using Regions.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9e: visiting (SIMULATOR ONLY; in the game the mod only reads visiting, V-42, and never creates it). Residents take
/// day trips and overnight stays in linked cities nearby and tourists come from abroad; what they spend on the shops'
/// services moves from home to the visited city; visitors take room on links; nobody moves.
/// </summary>
public class VisitingTests
{
    private readonly ITestOutputHelper _out;
    public VisitingTests(ITestOutputHelper output) => _out = output;

    private const string S = RegionDefaults.Services;

    /// <summary>Cities with people only (shops and city services come with them), joined by the given road links.</summary>
    private static RegionSimulation Region(Action<ModelParameters>? edit, (string Id, double People)[] cities, params (string Id, string A, string B, double Km, bool Broken)[] links)
    {
        var p = RegionDefaults.Parameters();
        edit?.Invoke(p);
        var s = new RegionScenario("visits", "visiting");
        s.Manifest.Parameters = p;
        foreach (var (id, people) in cities)
        {
            s.City(id, id);
            s.Publish(new SyntheticCity(id).Gate("oc-road", TransportMode.Road).People(people, p.PeopleGroups).Capture());
        }
        foreach (var l in links) s.Link(l.Id, l.A, "oc-road", l.B, "oc-road", TransportMode.Road, l.Km, broken: l.Broken);
        return RegionSimulation.From(s);
    }

    private static double Spending(CityModel c) => c.Use(S);

    [Fact]
    public void Visits_move_shop_spending_from_home_to_the_visited_city_and_never_change_the_region_total()
    {
        var sim = Region(p => p.Visits!.TouristRate = 0, new[] { ("big", 30000.0), ("town", 4000.0), ("village", 1500.0) },
                         ("l1", "big", "town", 20, false), ("l2", "town", "village", 40, false), ("l3", "big", "village", 70, false));
        var cities = sim.Cities.Values.ToList();
        var before = cities.ToDictionary(c => c.CityId, Spending);
        var people = cities.ToDictionary(c => c.CityId, c => c.TotalPopulation());
        PeopleDynamics.Visits(cities, sim.Scenario.Manifest);

        foreach (var c in cities)
        {
            var use = c.Uses[S];
            _out.WriteLine($"{c.CityId}: {c.Visits.DayTripsOut:F0} day trips and {c.Visits.OvernightStaysOut:F0} overnight stays out, {c.Visits.VisitorsIn:F0} visitors in; services {before[c.CityId]:F0} -> {Spending(c):F0}");
            Assert.True(c.Visits.DayTripsOut > 0 && c.Visits.VisitorsIn > 0);
            // Its use is what it had, less what its residents spend away, plus what visitors spend here.
            Assert.Equal(before[c.CityId] - use.SpendingAway + use.VisitorSpending, Spending(c), 6);
            Assert.Equal(people[c.CityId], c.TotalPopulation(), 9);                     // nobody moves
        }
        // Spending is moved, never made or lost: the region's total is unchanged.
        Assert.Equal(before.Values.Sum(), cities.Sum(Spending), 6);
        Assert.Equal(cities.Sum(c => c.Uses[S].SpendingAway), cities.Sum(c => c.Uses[S].VisitorSpending), 6);
        // The big city's shops gain, the towns' lose a little: home competes with the destinations (visits.homeWeight,
        // since step 9f), so the big city's residents mostly shop at home while the towns' residents go to its shops.
        Assert.True(Spending(cities.Single(c => c.CityId == "town")) < before["town"]);
        Assert.True(Spending(cities.Single(c => c.CityId == "big")) > before["big"]);

        // Every period of a long run too (with no tourists): what visitors spend is what residents spend away.
        for (var i = 0; i < 100; i++)
        {
            sim.Step();
            Assert.Equal(cities.Sum(c => c.Uses[S].SpendingAway), cities.Sum(c => c.Uses[S].VisitorSpending), 6);
        }
    }

    [Fact]
    public void Trips_need_a_link_within_trip_distance_to_a_city_with_shops()
    {
        double Visitors(params (string, string, string, double, bool)[] links)
        {
            var sim = Region(null, new[] { ("a", 6000.0), ("b", 6000.0) }, links);
            PeopleDynamics.Visits(sim.Cities.Values.ToList(), sim.Scenario.Manifest);
            return sim.City("b").Visits.VisitorsIn;
        }
        Assert.Equal(0, Visitors(), 9);                                                // no link
        Assert.Equal(0, Visitors(("l1", "a", "b", 150, false)), 9);                    // beyond tripMaxKm (100)
        Assert.Equal(0, Visitors(("l1", "a", "b", 30, true)), 9);                      // broken
        Assert.True(Visitors(("l1", "a", "b", 30, false)) > 0);
        Assert.True(Visitors(("l1", "a", "b", 150, false), ("l2", "a", "b", 90, false)) > 0);   // the shorter link counts

        // A city with no shops draws nobody.
        var sim = Region(null, new[] { ("a", 6000.0), ("b", 6000.0) }, ("l1", "a", "b", 30, false));
        sim.City("b").Industries.Remove("shops");
        PeopleDynamics.Visits(sim.Cities.Values.ToList(), sim.Scenario.Manifest);
        Assert.Equal(0, sim.City("b").Visits.VisitorsIn, 9);
        Assert.Equal(0, sim.City("a").Visits.DayTripsOut, 9);                          // nowhere to go: they shop at home
        // No visit good in the settings: no visiting at all.
        var none = Region(p => p.Visits!.Good = "", new[] { ("a", 6000.0), ("b", 6000.0) }, ("l1", "a", "b", 30, false));
        PeopleDynamics.Visits(none.Cities.Values.ToList(), none.Scenario.Manifest);
        Assert.All(none.Cities.Values, c => Assert.True(c.Visits.VisitorsIn == 0 && c.Visits.TouristsIn == 0 && c.Visits.DayTripsOut == 0));
    }

    [Fact]
    public void Nearer_and_more_attractive_cities_get_more_visitors()
    {
        // Home's residents can go to Near (20 km) or Far (80 km), the same size; nobody else can reach either.
        var sim = Region(p => p.Visits!.TouristRate = 0, new[] { ("home", 10000.0), ("near", 5000.0), ("far", 5000.0) },
                         ("l1", "home", "near", 20, false), ("l2", "home", "far", 80, false));
        PeopleDynamics.Visits(sim.Cities.Values.ToList(), sim.Scenario.Manifest);
        var (near, far) = (sim.City("near").Visits.VisitorsIn, sim.City("far").Visits.VisitorsIn);
        Assert.True(near > far);
        Assert.Equal((1 + 80 / 50.0) / (1 + 20 / 50.0), near / far, 6);               // pull: attraction / (1 + km / 50)

        // Two at the same distance: the one with twice the shops draws twice the visitors.
        var sizes = Region(p => p.Visits!.TouristRate = 0, new[] { ("home", 10000.0), ("big", 8000.0), ("small", 4000.0) },
                           ("l1", "home", "big", 40, false), ("l2", "home", "small", 40, false));
        PeopleDynamics.Visits(sizes.Cities.Values.ToList(), sizes.Scenario.Manifest);
        Assert.Equal(sizes.City("big").Capacity(S) / sizes.City("small").Capacity(S),
                     sizes.City("big").Visits.VisitorsIn / sizes.City("small").Visits.VisitorsIn, 6);
        Assert.True(sizes.City("big").Visits.VisitorsIn > 1.9 * sizes.City("small").Visits.VisitorsIn);
    }

    [Fact]
    public void Tourists_from_abroad_add_spending_but_not_people()
    {
        var sim = Region(null, new[] { ("resort", 6000.0) });
        var resort = sim.City("resort");
        var before = Spending(resort);
        var people = resort.TotalPopulation();
        PeopleDynamics.Visits(sim.Cities.Values.ToList(), sim.Scenario.Manifest);
        Assert.Equal(0.01 * resort.Capacity(S), resort.Visits.TouristsIn, 9);           // touristRate x its shops' capacity
        Assert.Equal(before + 1.5 * resort.Visits.TouristsIn, Spending(resort), 6);     // each spends 1.5
        Assert.Equal(people, resort.TotalPopulation(), 9);
        Assert.Equal(0, resort.Visits.DayTripsOut, 9);                                  // no linked city: nobody goes out

        // Over a year: the shops sell more (and employ more), the city's people are not counted with the tourists.
        var none = Region(p => p.Visits!.TouristRate = 0, new[] { ("resort", 6000.0) });
        var many = Region(p => p.Visits!.TouristRate = 0.05, new[] { ("resort", 6000.0) });
        none.Run(360); many.Run(360);
        var (a, b) = (none.City("resort"), many.City("resort"));
        _out.WriteLine($"no tourists: shops sell {a.Output(S):F0}, {a.TotalPopulation():F0} people; {b.Visits.TouristsIn:F0} tourists: shops sell {b.Output(S):F0}, {b.TotalPopulation():F0} people");
        Assert.True(b.Output(S) > 1.05 * a.Output(S));
        Assert.True(b.People.Values.Sum(g => g.ShopJobs) > a.People.Values.Sum(g => g.ShopJobs));
        Assert.Equal(0, b.InternalArrivals + b.InternalDepartures, 9);
    }

    [Fact]
    public void The_loaded_citys_trips_out_are_read_and_credited_to_closed_cities_and_the_mod_never_sets_visitors()
    {
        // The interface to the game has no way to set visitors: only reading.
        var members = typeof(IGameCity).GetMethods().Select(m => m.Name).ToList();
        Assert.DoesNotContain(members, m => m.Contains("Visit") || m.Contains("Tourist") || m.Contains("Trip"));

        // Corridor: Carford (loaded) and Midway (closed) are joined by a 60 km road; Ironvale is 300 km from Midway.
        // homeWeight 0: all its trips are credited to the region (with home competing, only a share is; tested below).
        var play = PlaySessionTests.Start("corridor", edit: p => p.Visits!.HomeWeight = 0);
        play.Load("carford");
        play.Play(1);
        var game = play.Game.Running!;
        var tripsOut = game.Visits.DayTripsOut + game.Visits.OvernightStaysOut;
        Assert.True(tripsOut > 0);
        // The game reports them (V-42, read only).
        var figures = play.Loaded!.ReadFigures();
        Assert.Equal(tripsOut, figures.Visits!.DayTripsOut!.Value + figures.Visits.OvernightStaysOut!.Value, 9);
        play.Play(1);
        // The next morning the mod credited them to Midway, the only closed city in reach (nobody else can reach it).
        var midway = play.Storage.ReadEstimate("midway")!;
        Assert.Equal(tripsOut, midway.Visits.VisitorsIn, 6);
        Assert.Equal(tripsOut, play.Clock.VisitorTrips["mc-road-01"], 6);
        Assert.True(midway.Uses[S].VisitorSpending > 0.5 * tripsOut);
        // Ironvale is too far to visit.
        Assert.Equal(0, play.Storage.ReadEstimate("ironvale")!.Visits.VisitorsIn, 9);

        // In the loaded city, visitors are the game's own: its tourists, at its own rate, and nobody from Midway, whose
        // residents' trips to it are not added.
        foreach (var day in play.Play(30))
        {
            var c = day.Of("carford");
            Assert.Equal(0, c.VisitorsIn!.Value, 9);
            Assert.True(c.TouristsIn > 0);
        }
        Assert.Equal(play.Settings.Visits!.TouristRate * game.Capacity(S), game.Visits.TouristsIn, 9);
        // Midway's own residents still visit nobody but Carford: no closed city is in reach, so they stay home.
        Assert.Equal(0, play.Storage.ReadEstimate("midway")!.Visits.DayTripsOut, 9);
    }

    [Fact]
    public void Visitors_take_room_on_links_and_busy_tourist_routes_make_freight_dearer()
    {
        // Corridor with congestion (no scarcity pricing): steel for Carford comes over the 60 km Midway-Carford road (capacity 1,000 a day). Load
        // Lonepeak (cut off), so Carford and Midway are both closed and visit each other over that road.
        DayRecord Run(double tripLoad)
        {
            var play = PlaySessionTests.Start("corridor", edit: p => { p.Scarcity = null; p.Congestion = new CongestionRule(); p.Visits!.TripLoad = tripLoad;
                                                                                  p.Visits.HomeWeight = 0; });   // everyone who would travel does (as in 9e): a busy road
            play.Load("lonepeak");
            var days = play.Play(30);
            var visitors = play.Clock.VisitorTrips.TryGetValue("mc-road-01", out var v) ? v : 0;
            var load = ModRuntime.PeopleTraffic(play.Clock, play.Settings);
            _out.WriteLine($"trip load {tripLoad}: {visitors:F0} visitors on the road, people traffic {load.GetValueOrDefault("mc-road-01"):F0}, Carford's steel {days[^1].Of("carford").BuyTarget:F2}");
            Assert.True(visitors > 100);
            Assert.Equal(play.Clock.CommuterLoads.GetValueOrDefault("mc-road-01") + tripLoad * visitors, load["mc-road-01"], 6);
            return days[^1];
        }
        var quiet = Run(0);
        var busy = Run(3);
        Assert.True(busy.Of("carford").BuyTarget > quiet.Of("carford").BuyTarget + 0.5,
                    $"steel {quiet.Of("carford").BuyTarget} -> {busy.Of("carford").BuyTarget}");
    }

    [Fact]
    public void Visitors_are_not_people_moving_the_ledger_and_catch_up_are_unchanged()
    {
        // Trips that spend nothing and take no room change nothing at all: the people ledger, populations and catch-up are
        // exactly as with no visiting. So visitors are never counted as people moving.
        string Run(Action<ModelParameters> edit)
        {
            var play = PlaySessionTests.Start("chains", edit: edit);
            play.Load("greenfield");
            var a = play.Play(30);
            play.Apply(new RegionChange { Good = "Grain", CityId = "greenfield", HomesPercent = 30 });
            play.Switch("millbrook");
            var b = play.Play(30);
            var preview = string.Join(";", play.Preview("greenfield")!.Describe(play.Settings));
            return string.Join("|", a.Concat(b).SelectMany(d => d.Cities).Select(c => $"{c.Population:R}:{c.Output:R}:{c.Use:R}"))
                   + $"#{play.Clock.PeopleFromAbroad:R}/{play.Clock.PeopleToAbroad:R}#{preview}";
        }
        var off = Run(p => p.Visits = null);
        var trips = Run(p => { p.Visits!.DayTripSpending = 0; p.Visits.OvernightSpending = 0; p.Visits.TouristRate = 0; p.Visits.TripLoad = 0; });
        Assert.Equal(off, trips);
        // And the trips did happen.
        var play = PlaySessionTests.Start("chains", edit: p => { p.Visits!.DayTripSpending = 0; p.Visits.OvernightSpending = 0; });
        play.Load("carford");
        Assert.Contains(play.Play(3)[^1].Cities, c => c.VisitorsIn > 0);
    }

    [Fact]
    public void A_saved_city_keeps_its_visitors_apart_from_its_own_use()
    {
        // Town is visited from the big city: its services use includes the visitors. Saved (published) and estimated again
        // from its figures, the visitors' spending is not taken for its own: the next period's visits come on top of the
        // same use as before.
        // homeWeight 0: the big city's residents travel as in 9e, so the town gets more visitors than it sends out.
        var sim = Region(p => { p.Visits!.TouristRate = 0; p.Visits.HomeWeight = 0; }, new[] { ("big", 30000.0), ("town", 4000.0) }, ("l1", "big", "town", 20, false));
        sim.Run(5);
        var town = sim.City("town");
        Assert.True(town.Uses[S].VisitorSpending > town.Uses[S].SpendingAway);
        var snapshot = sim.Scenario.LatestSnapshots.Single(s => s.CityId == "town");
        Assert.Equal(town.Uses[S].VisitorSpending, snapshot.Visits!.SpendingIn!.Value, 9);
        Assert.Equal(town.Use(S), snapshot.Resources.Single(r => r.ResourceId == S).InputUsePerGameDay!.Value, 6);
        double Own(CityModel c) => c.Use(S) - c.Uses[S].VisitorSpending + c.Uses[S].SpendingAway;
        var again = CityModel.FromSnapshot(snapshot, sim.Settings);
        Assert.Equal(town.Use(S), again.Use(S), 6);
        Assert.Equal(Own(town), Own(again), 6);                                          // its own use, without the visitors
        Assert.Equal(town.Uses[S].VisitorSpending, again.Uses[S].VisitorSpending, 9);
        Assert.Equal(town.Visits.VisitorsIn, again.Visits.VisitorsIn, 9);
        // Without the visiting figures the visitors' spending would be taken for the town's own, and counted again by the
        // next period's visits.
        snapshot.Visits = null;
        var naive = CityModel.FromSnapshot(snapshot, sim.Settings);
        Assert.Equal(Own(town) + town.Uses[S].VisitorSpending - town.Uses[S].SpendingAway, Own(naive), 6);
    }

    [Fact]
    public void Visiting_is_deterministic()
    {
        string Run()
        {
            var play = PlaySessionTests.Start("chains");
            play.Load("millbrook");
            var a = play.Play(40);
            play.Switch("carford");
            var b = play.Play(40);
            return string.Join("|", a.Concat(b).SelectMany(d => d.Cities).Select(c => $"{c.VisitorsIn:R}:{c.TouristsIn:R}:{c.VisitorsOut:R}:{c.Use:R}"))
                   + string.Join(",", play.Clock.VisitorTrips.Select(kv => $"{kv.Key}={kv.Value:R}"));
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void Visiting_settings_are_checked_and_labelled_in_the_sandbox()
    {
        var p = RegionDefaults.Chains();
        Assert.Empty(SettingsCheck.Problems(p));
        p.Visits!.Good = "Nothing";
        p.Visits.DayTripShare = 1.5;
        p.Visits.DistanceDecayKm = 0;
        p.Visits.TouristRate = -1;
        p.Visits.TripLoad = double.NaN;
        var problems = SettingsCheck.Problems(p);
        foreach (var name in new[] { "visits.good", "visits.dayTripShare", "visits.distanceDecayKm", "visits.touristRate", "visits.tripLoad" })
            Assert.Contains(problems, x => x.Contains(name));
        p.Visits = null;                                                                 // off
        Assert.Empty(SettingsCheck.Problems(p));
        p.Visits = new VisitRule { Good = "" };                                         // no visit good: off too
        Assert.Empty(SettingsCheck.Problems(p));

        // Every visiting setting has a label in the sandbox's settings editor.
        var html = File.ReadAllText(Regions.Contracts.Tests.Repo.Path("RegionsPlayground", "wwwroot", "index.html"));
        Assert.Contains("visits: [\"Visiting (simulator only)\"", html);
        foreach (var prop in typeof(VisitRule).GetProperties().Select(x => char.ToLowerInvariant(x.Name[0]) + x.Name[1..]))
            Assert.True(html.Contains($" {prop}: \"") || html.Contains($"\"visits.{prop}\": \""), $"no label for visits.{prop}");
    }

    /// <summary>The numbers in RegionsPlayground/README.md, "Try this" for visiting.</summary>
    [Fact]
    public void The_sandbox_try_this_for_visiting_gives_the_numbers_in_the_readme()
    {
        // Load "chains", select Greenfield and the Greenfield-Millbrook road (day 0).
        var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
        var a = Playground.Playground.Analyze(model);
        Assert.Empty(a.Errors);
        var g = a.Estimates["greenfield"];
        _out.WriteLine($"day 0: gm-road {a.LinkVisitors["gm-road"]:F1}; Greenfield in {g.VisitorsIn:F1}, tourists {g.TouristsIn:F1}, out {g.VisitorsOut:F1}");
        Assert.InRange(g.VisitorsIn, 38, 45);                    // "about 42 visitors a day from the region's cities"
        Assert.InRange(g.TouristsIn, 115, 125);                  // "120 tourists from abroad"
        Assert.InRange(g.VisitorsOut, 68, 76);                   // "72 of its residents away"
        Assert.InRange(a.LinkVisitors["gm-road"], 108, 120);     // "about 114 visitors a day"
        _out.WriteLine($"day 0: gm-road {a.LinkVisitors["gm-road"]:F0} visitors; Greenfield {g.VisitorsIn:F0} visitors in, {g.TouristsIn:F0} tourists, {g.VisitorsOut:F0} out, spend {g.VisitorSpending:F0} in, {g.SpendingAway:F0} away; links {string.Join(", ", a.LinkVisitors.Select(kv => $"{kv.Key} {kv.Value:F0}"))}");

        // Start, load Millbrook, play 30 days; then again with visiting switched off.
        (Simulator.DayRecord Day, Regions.Mod.RegionClock Clock, double Shops) Run(bool visiting)
        {
            var m = Playground.Playground.FromScenario(Scenarios.Build("chains"));
            if (!visiting) m.Settings.Visits = null;
            Playground.PlayResponse Act(Playground.PlayRequest r) { var x = Playground.Playground.Play(r); Assert.Empty(x.Errors); return x; }
            var w = Act(new Playground.PlayRequest { Action = "start", Model = m }).World;
            w = Act(new Playground.PlayRequest { Action = "load", City = "millbrook", World = w }).World;
            var end = Act(new Playground.PlayRequest { Action = "play", Days = 30, World = w });
            return (end.Days[^1], end.Clock!, end.World!.Mod.ReadEstimate("greenfield")!.Output(S));
        }
        var on = Run(true);
        var off = Run(false);
        var gf = on.Day.Of("greenfield", "Grain");
        var mb = on.Day.Of("millbrook", "Grain");
        _out.WriteLine($"day 30: Greenfield {gf.VisitorsIn:F0} visitors in, {gf.TouristsIn:F0} tourists, {gf.VisitorsOut:F0} out; Millbrook (loaded) {mb.VisitorsIn:F0} in, {mb.TouristsIn:F0} tourists, {mb.VisitorsOut:F0} out; gm-road {on.Clock.VisitorTrips.GetValueOrDefault("gm-road"):F0}; Greenfield's shops sell {on.Shops:F0}, {off.Shops:F0} with visiting off");
        Assert.InRange(mb.VisitorsOut!.Value, 212, 228);          // "the game's own, about 220 a day"
        Assert.Equal(0, mb.VisitorsIn!.Value, 9);                 // the mod adds no visitors to the loaded city
        Assert.InRange(gf.VisitorsIn!.Value, 38, 46);             // "about 42 visitors a day" (home competes for Millbrook's trips too)
        Assert.Equal(0, gf.VisitorsOut!.Value, 9);                // "its own residents stay home"
        Assert.InRange(on.Shops, 9160, 9260);                     // "about 9,210 a day"
        Assert.InRange(off.Shops, 8950, 9050);                    // "against 9,000 with visiting switched off"
    }
}
