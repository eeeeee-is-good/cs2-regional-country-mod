using Regions.Contracts;
using Regions.Engine;
using Regions.Mod;
using Regions.Simulator;
using Xunit;
using Xunit.Abstractions;

namespace Regions.ScenarioTests;

/// <summary>
/// Step 9c: goods have a stage (raw, part, finished); people buy finished goods only, per person; longer chains, with a
/// two-input good (cars from steel and plastics); cost passes down the chain. The "chains" example: Greenfield (grain),
/// Millbrook (food), Ironvale (ore, steel), Petrolia (oil, plastics), Carford (the port, cars).
/// </summary>
public class FinishedGoodsTests
{
    private readonly ITestOutputHelper _out;
    public FinishedGoodsTests(ITestOutputHelper output) => _out = output;

    private static RegionSimulation Chains(Action<RegionScenario>? setup = null)
    {
        var s = Scenarios.Build("chains");
        s.Manifest.Parameters.Scarcity = new ScarcityRule { PremiumSlope = 0.25, MaxPremium = 1.0 };
        s.Manifest.Parameters.Congestion = new CongestionRule();
        setup?.Invoke(s);
        return RegionSimulation.From(s);
    }

    private static ModelParameters Settings() => RegionDefaults.Chains();

    private static CityModel City(ModelParameters p, double? people, params (string Good, double Output, double Use)[] goods)
    {
        var c = new SyntheticCity("x").Gate("oc-road", TransportMode.Road);
        if (people is double n) c.People(n, p.PeopleGroups);
        foreach (var g in goods) c.Resource(g.Good, g.Output, g.Use, g.Output > 0 ? g.Output : null, g.Output > 0 ? 1 : 0);
        return CityModel.FromSnapshot(c.Capture(), p);
    }

    [Fact]
    public void People_buy_finished_goods_per_person_and_raw_goods_and_parts_go_to_businesses()
    {
        var p = Settings();
        // 10,000 people; it reports 700 food (0.05 each = 500 for households, 200 other business use), 30 cars (0.005
        // each = 50: the reported figure is too low, so it is raised to what households use), 400 steel (a part: all
        // business use, for example construction) and 300 ore (raw: all business use).
        var city = City(p, 10000, ("Food", 0, 700), ("Cars", 0, 30), ("Steel", 0, 400), ("Ore", 0, 300));
        Assert.Equal((500, 200), (city.Uses["Food"].HouseholdUse, city.Uses["Food"].BusinessUse));
        Assert.Equal((50, 0), (city.Uses["Cars"].HouseholdUse, city.Uses["Cars"].BusinessUse));
        Assert.Equal((0, 400), (city.Uses["Steel"].HouseholdUse, city.Uses["Steel"].BusinessUse));
        Assert.Equal((0, 300), (city.Uses["Ore"].HouseholdUse, city.Uses["Ore"].BusinessUse));
        // Setting it up again changes nothing.
        GoodsDynamics.SetUpHouseholdUse(city, p);
        Assert.Equal((500, 200), (city.Uses["Food"].HouseholdUse, city.Uses["Food"].BusinessUse));

        // A good with no stage keeps the old split (economy.businessShareOfUse), so older regions keep their numbers.
        var old = Settings();
        old.Goods.Single(g => g.Id == "Steel").Stage = null;
        var steel = City(old, 10000, ("Steel", 0, 400)).Uses["Steel"];
        Assert.Equal((200, 200), (steel.HouseholdUse, steel.BusinessUse));
    }

    [Fact]
    public void A_city_given_people_later_buys_finished_goods_for_them()
    {
        // A city that reports no people gets the groups' defaults (6,000) when the region starts (PeopleDynamics.Attach).
        var p = Settings();
        var city = City(p, null, ("Food", 0, 200), ("Grain", 0, 100));
        Assert.Equal(100, city.Uses["Food"].HouseholdUse, 9);                  // no people yet: the old split of 200
        Assert.Equal((0, 100), (city.Uses["Grain"].HouseholdUse, city.Uses["Grain"].BusinessUse));
        PeopleDynamics.Attach(city, p);
        Assert.Equal(6000 * 0.05, city.Uses["Food"].HouseholdUse, 9);
        Assert.Equal(0, city.Uses["Food"].BusinessUse, 9);                     // 200 reported, 300 for households
    }

    [Fact]
    public void Household_use_of_a_finished_good_follows_spending_per_person_and_price()
    {
        var p = Settings();
        var city = City(p, 10000, ("Cars", 0, 50));
        var cars = city.Uses["Cars"];
        // More people at the same spending per person: use grows with them.
        foreach (var g in city.People.Values) { g.Population *= 1.2; g.Employed *= 1.2; g.Unemployed *= 1.2; }
        PeopleDynamics.BusinessesAndSpending(city, p);
        Assert.Equal(60, cars.HouseholdBaseUse, 6);
        // Dearer cars: households cut back (price sensitivity 1).
        for (var i = 0; i < 60; i++) GoodsDynamics.Step(city, p, g => g == "Cars" ? (i == 0 ? 400 : 500) : 100, _ => null);
        Assert.Equal(60 * 400.0 / 500, cars.HouseholdUse, 3);
    }

    [Fact]
    public void Per_person_use_is_only_for_finished_goods()
    {
        var p = Settings();
        p.Goods.Single(g => g.Id == "Steel").HouseholdUsePerPerson = 0.01;
        Assert.Contains(SettingsCheck.Problems(p), x => x.Contains("goods[Steel].householdUsePerPerson"));
        p.Goods.Single(g => g.Id == "Steel").HouseholdUsePerPerson = 0;
        p.Goods.Single(g => g.Id == "Food").HouseholdUsePerPerson = -1;
        Assert.Contains(SettingsCheck.Problems(p), x => x.Contains("goods[Food].householdUsePerPerson"));
        p.Goods.Single(g => g.Id == "Food").HouseholdUsePerPerson = 0.05;
        p.Goods.Single(g => g.Id == "Food").ExportPrice = -3;
        Assert.Contains(SettingsCheck.Problems(p), x => x.Contains("goods[Food].exportPrice"));
        p.Goods.Single(g => g.Id == "Food").ExportPrice = null;
        p.Game.ImportVolumeThreshold = 0;
        Assert.Contains(SettingsCheck.Problems(p), x => x.Contains("game.importVolumeThreshold"));
        p.Game.ImportVolumeThreshold = 2500;
        Assert.Empty(SettingsCheck.Problems(p));
    }

    [Fact]
    public void The_example_region_is_balanced_on_day_zero_and_stays_so()
    {
        // Every factory can be staffed, each good is made as fast as the region uses it, and prices are the producer
        // prices; a year later nothing has moved by more than 1%.
        var sim = Chains();
        foreach (var c in sim.Cities.Values)
            foreach (var i in c.Industries.Values)
                Assert.True(GoodsDynamics.StaffedShare(c, sim.Settings, i) >= 1 - 1e-9, $"{c.CityId}/{i.IndustryId} cannot be staffed");
        foreach (var good in sim.Settings.Goods.Select(g => g.Id))
            Assert.Equal(sim.Cities.Values.Sum(c => c.Use(good)), sim.Cities.Values.Sum(c => c.Output(good)), 6);
        var first = sim.Step();
        foreach (var x in first.Cities.Where(x => x.SellTarget != null))
            Assert.Equal(sim.Settings.Goods.Single(g => g.Id == x.ResourceId).ProducerPrice, x.SellTarget!.Value, 9);
        sim.Run(360);
        var last = sim.History[^1];
        foreach (var x in first.Cities)
        {
            var y = last.Of(x.CityId, x.ResourceId);
            // Step 9e: the shops' sales move with visiting: tourists from abroad add about 2% to them, and residents' trips
            // move a little between the cities (Millbrook, between Greenfield and Carford, gains most: 11,250 -> about
            // 11,640, +3.4%). So they are held to 5%; every other good to 1%.
            var band = x.ResourceId == RegionDefaults.Services ? 0.05 : 0.01;
            if (x.ResourceId == RegionDefaults.Services) _out.WriteLine($"{x.CityId} services {x.Output:F0} -> {y.Output:F0}");
            Assert.InRange(y.Output, (1 - band) * x.Output - 1e-9, (1 + band) * x.Output + 1e-9);
            if (x.BuyApplied is double b) Assert.InRange(y.BuyApplied!.Value, 0.99 * b, 1.01 * b);
            if (x.SellApplied is double s) Assert.InRange(y.SellApplied!.Value, 0.99 * s, 1.01 * s);
        }
        Assert.All(sim.Cities.Values, c => Assert.InRange(c.UnemploymentRate(), 0, 0.06));
    }

    [Fact]
    public void A_two_input_factory_that_can_bring_in_neither_input_is_limited_by_the_scarcer_one_it_makes()
    {
        // A city with a car factory (2 steel + 1 plastics a car), its own steel mill making 100 steel (enough for 50 cars)
        // and plastics plant making 80 plastics (enough for 80), and no way to bring either in: at most 50 cars.
        var p = Settings();
        var city = City(p, 30000, ("Cars", 200, 0), ("Steel", 100, 0), ("Plastics", 80, 0), ("Ore", 1000, 0), ("Oil", 1000, 0));
        var cars = city.Industries["car-factory"];
        double? Buy(string g) => g == "Steel" || g == "Plastics" ? null : 50;
        for (var i = 0; i < 100; i++) GoodsDynamics.Step(city, p, Buy, g => p.Goods.Single(x => x.Id == g).ProducerPrice);
        Assert.InRange(cars.Output, 0, Math.Min(city.Output("Steel") / 2, city.Output("Plastics")) + 1e-6);
        Assert.True(cars.Output > 0.9 * Math.Min(city.Output("Steel") / 2, city.Output("Plastics")), $"{cars.Output}");
        // With plastics the scarcer one, plastics limits it instead.
        city.Industries["plastics-plant"].Output = 40; city.Industries["plastics-plant"].BaseOutput = 40;
        for (var i = 0; i < 100; i++) GoodsDynamics.Step(city, p, Buy, g => p.Goods.Single(x => x.Id == g).ProducerPrice);
        Assert.InRange(cars.Output, 0, city.Output("Plastics") + 1e-6);
        // Its margin counts both inputs: 2 steel x 100 + 1 plastics x 80 (and, since step 9d, 0.4 office services x 50).
        var costs = GoodsDynamics.InputCosts(city, p, "car-factory", Buy, g => p.Goods.Single(x => x.Id == g).ProducerPrice);
        Assert.Equal(new[] { "OfficeServices", "Plastics", "Steel" }, costs.Select(c => c.Good));
        Assert.Equal(280 + 20, costs.Sum(c => c.Cost), 9);
    }

    /// <summary>Carford's cars after 200 periods, with and without a change made on period 5.</summary>
    private (double Cars, double CarPrice, double SteelPrice, double PlasticsPrice, double MillbrookCarPrice) Cars(RegionSimulation sim, Action<RegionSimulation> change)
    {
        sim.Run(5);
        change(sim);
        sim.Run(200);
        var r = sim.History[^1];
        var result = (sim.City("carford").Output("Cars"), r.Of("carford", "Cars").SellApplied!.Value, r.Of("carford", "Steel").BuyApplied!.Value,
                      r.Of("carford", "Plastics").BuyApplied!.Value, r.Of("millbrook", "Cars").BuyApplied!.Value);
        _out.WriteLine($"cars {result.Item1:F1} at {result.Item2:F2} (Millbrook pays {result.Item5:F2}); steel {result.Item3:F2}, plastics {result.Item4:F2}");
        return result;
    }

    [Fact]
    public void A_steel_tariff_makes_cars_dearer_and_fewer_when_the_car_city_imports_its_steel()
    {
        // Ironvale's steel mill closes, so Carford imports its steel through its port (128 + 42 freight = 170). A 30%
        // tariff on world steel makes it 208.4: 2 x 38.4 = 76.8 more per car. The car factory's margin thins, it makes
        // fewer cars, and the cities that buy from Carford bid its cars up (scarcity). Steel from inside the region pays
        // no customs, so with Ironvale's mill open the tariff changes nothing.
        void Close(RegionSimulation s) { var m = s.Industry("ironvale", "Steel"); m.Companies = m.BaseOutput = 0; }
        var free = Cars(Chains(), Close);
        var taxed = Cars(Chains(), s => { Close(s); s.Settings.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 30 }); });
        Assert.InRange(free.SteelPrice, 170, 172);            // a little congestion at the port
        Assert.InRange(taxed.SteelPrice, 208.4, 210.4);
        Assert.True(taxed.Cars < 0.95 * free.Cars, $"cars {free.Cars} -> {taxed.Cars}");
        Assert.True(taxed.CarPrice > free.CarPrice + 5, $"car price {free.CarPrice} -> {taxed.CarPrice}");
        Assert.True(taxed.MillbrookCarPrice > free.MillbrookCarPrice + 5);

        var open = Cars(Chains(), _ => { });
        var openTaxed = Cars(Chains(), s => s.Settings.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = 30 }));
        Assert.Equal(open.Cars, openTaxed.Cars, 6);
    }

    [Fact]
    public void A_jam_on_the_plastics_road_makes_cars_dearer_and_fewer()
    {
        // The road from Petrolia (plastics) to Carford can only take 100 a day: freight on it rises to its ceiling (4x),
        // plastics land at 120 instead of 90 (the world's are dearer still, 96 + 42 = 138), so each car costs 30 more to
        // make, Carford makes fewer, and its cars get dearer.
        var calm = Cars(Chains(), _ => { });
        var jammed = Cars(Chains(), s => s.Scenario.Manifest.Links.Single(l => l.LinkId == "pc-road").CapacityPerDay = 100);
        Assert.True(jammed.PlasticsPrice > calm.PlasticsPrice + 20, $"plastics {calm.PlasticsPrice} -> {jammed.PlasticsPrice}");
        Assert.True(jammed.Cars < 0.98 * calm.Cars, $"cars {calm.Cars} -> {jammed.Cars}");
        Assert.True(jammed.CarPrice > calm.CarPrice + 2, $"car price {calm.CarPrice} -> {jammed.CarPrice}");
    }

    /// <summary>
    /// Swings do not grow up a chain. Car use falls 20% (in Carford, or everywhere); output of cars, then steel and
    /// plastics, then ore and oil follows. Measured: each good's relative swing (max - min over the mean) in windows of
    /// 100 periods after the shock. It must settle (no larger in a later window than in the one before, give or take
    /// 0.1%), and the total relative move of each upstream good must stay within 1.2x the move of the good it is made
    /// into, plus 1% of noise. Why 1.2x: a fixed recipe passes a relative change in output up the chain at most one for
    /// one (inputs per unit are fixed, and other uses of the input, such as steel for building, do not move), and a
    /// cheaper input only adds the supply elasticity's small reaction on top (0.6 of a price change limited to the price
    /// step); the extra 0.2 covers that. In the closed region (no world connection) producers make what the region buys
    /// plus 10% headroom, so the shock reaches every step; with the port, exports at the world's fixed price absorb most
    /// of it.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Swings_do_not_grow_up_the_chain(bool closedRegion, bool everywhere)
    {
        var sim = Chains(s => { if (closedRegion) s.Manifest.WorldGateways.Clear(); });
        sim.Run(20);
        foreach (var c in sim.Cities.Values.Where(c => everywhere || c.CityId == "carford"))
        {
            var u = c.Uses["Cars"];
            u.HouseholdBaseUse *= 0.8; u.InitialHouseholdUse *= 0.8; u.BusinessUse *= 0.8;
        }
        var outputs = new Dictionary<string, List<double>>();
        var chain = new[] { ("Cars", "carford"), ("Steel", "ironvale"), ("Plastics", "petrolia"), ("Ore", "ironvale"), ("Oil", "petrolia") };
        var before = chain.ToDictionary(x => x.Item1, x => sim.City(x.Item2).Output(x.Item1));
        foreach (var (g, _) in chain) outputs[g] = new List<double>();
        for (var k = 0; k < 400; k++)
        {
            sim.Step();
            foreach (var (g, c) in chain) outputs[g].Add(sim.City(c).Output(g));
        }
        double Swing(string g, int from, int to) { var w = outputs[g].GetRange(from, to - from); return (w.Max() - w.Min()) / Math.Max(1e-9, w.Average()); }
        double Move(string g) => Math.Abs(outputs[g][^1] - before[g]) / before[g];
        foreach (var (g, _) in chain)
        {
            _out.WriteLine($"{g}: move {Move(g):P2}, swings {Swing(g, 0, 100):P3} {Swing(g, 100, 200):P3} {Swing(g, 200, 300):P3} {Swing(g, 300, 400):P3}");
            Assert.True(Swing(g, 200, 300) <= Swing(g, 100, 200) + 0.001 && Swing(g, 300, 400) <= Swing(g, 200, 300) + 0.001,
                        $"{g}: swing grows after the shock");
            Assert.True(Swing(g, 300, 400) < 0.005, $"{g}: still swinging {Swing(g, 300, 400):P2}");
        }
        foreach (var (up, down) in new[] { ("Steel", "Cars"), ("Plastics", "Cars"), ("Ore", "Steel"), ("Oil", "Plastics") })
            Assert.True(Move(up) <= 1.2 * Move(down) + 0.01, $"{up} moved {Move(up):P2}, more than {down}'s {Move(down):P2}");
        if (closedRegion) Assert.True(Move("Cars") > 0.05, "the shock reaches the car factory");
    }

    [Fact]
    public void The_sandbox_shows_what_each_input_costs_per_unit_made()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
        Assert.Equal(20000, model.Cities.Single(c => c.Id == "carford").Population);
        var a = Playground.Playground.Analyze(model);
        Assert.Empty(a.Errors);
        var cars = Assert.Single(a.Cities["carford"]["Cars"].Production);
        Assert.Equal("Car factory", cars.IndustryName);
        Assert.Equal(400, cars.SellsFor);
        // Since step 9d cars also use a little office services, which Carford makes itself (its own price, 50).
        Assert.Equal(new[] { "OfficeServices", "Plastics", "Steel" }, cars.Inputs.Select(i => i.Good));
        var engine = new LandedCostEngine();
        var state = Playground.Playground.ToState(model);
        double Landed(string good) { var q = engine.Quote(state, new QuoteRequest { DestCityId = "carford", ResourceId = good }); return q.Offers[q.SelectedOfferIndex!.Value].LandedPrice!.Value; }
        Assert.Equal(2, cars.Inputs[2].PerUnit);
        Assert.Equal(Landed("Steel"), cars.Inputs[2].Price, 9);
        Assert.Equal(Landed("Plastics"), cars.Inputs[1].Price, 9);
        Assert.Equal(50, cars.Inputs[0].Price, 9);
        Assert.Equal(2 * Landed("Steel") + Landed("Plastics") + 0.4 * 50, cars.InputCost, 9);
        // Ironvale makes its own ore: the steel mill's ore costs Ironvale's own price.
        var mill = Assert.Single(a.Cities["ironvale"]["Steel"].Production);
        Assert.Equal(20, mill.Inputs.Single(i => i.Good == "Ore").Price, 9);
        Assert.Empty(a.Cities["carford"]["Food"].Production);
    }

    /// <summary>The numbers in RegionsPlayground/README.md, "Try this" for longer chains.</summary>
    [Fact]
    public void The_sandbox_try_this_for_chains_gives_the_numbers_in_the_readme()
    {
        var model = Playground.Playground.FromScenario(Scenarios.Build("chains"));
        Playground.ProductionCost Cars() { var a = Playground.Playground.Analyze(model); Assert.Empty(a.Errors); return a.Cities["carford"]["Cars"].Production.Single(); }
        var calm = Cars();
        _out.WriteLine($"calm: {string.Join(", ", calm.Inputs.Select(i => $"{i.Good} {i.PerUnit} x {i.Price:F2} = {i.Cost:F2}"))}; inputs {calm.InputCost:F2} vs {calm.SellsFor}");
        // (Since step 9d a car also uses 0.4 office services, made in Carford at 50: 20 more.)
        Assert.Equal(90.19, calm.Inputs[1].Price, 2);       // plastics from Petrolia: 80 + 10 freight, a little congestion
        Assert.Equal(125.67, calm.Inputs[2].Price, 2);      // steel from Ironvale
        Assert.Equal(361.54, calm.InputCost, 2);
        model.Links.Single(l => l.Id == "pc-road").CapacityPerDay = 100;
        var jammed = Cars();
        _out.WriteLine($"jammed: {string.Join(", ", jammed.Inputs.Select(i => $"{i.Good} {i.PerUnit} x {i.Price:F2} = {i.Cost:F2}"))}; inputs {jammed.InputCost:F2} vs {jammed.SellsFor}");
        Assert.Equal(120, jammed.Inputs[1].Price, 2);       // freight on the jammed road at its ceiling: 10 x 4
        Assert.Equal(391.34, jammed.InputCost, 2);
    }
}
