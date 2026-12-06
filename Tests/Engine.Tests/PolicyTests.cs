using Regions.Contracts;
using Xunit;

namespace Regions.Engine.Tests;

/// <summary>The import tariff (G04), the only policy: it raises world offers and never touches trade between cities.</summary>
public class PolicyTests
{
    private static Fixture WithTariff(double percent, double specific = 0, string resource = "Steel")
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Parameters.ImportTariffs.Add(new ImportTariff { ResourceId = resource, AdValoremPercent = percent, SpecificPerUnit = specific });
        return f;
    }

    [Fact]
    public void G04_tariff_raises_only_the_world_offer()
    {
        var q = WithTariff(25).Quote();
        Q.AssertEligible(q.World(), 172); // 128 + 12 + 25% of 128
        Assert.Equal(32, q.World().Tariff);
        Q.AssertEligible(q.From("city-a"), 134, "ab-rail-01"); // between cities: no customs
        Assert.Equal(0, q.From("city-a").Tariff);
    }

    [Fact]
    public void G04_tariff_can_flip_the_winner_to_the_domestic_supplier()
    {
        var f = WithTariff(10);
        f.RemoveLink("ab-rail-01");
        var q = f.Quote();
        Assert.Equal(152.8, q.World().LandedPrice!.Value, 9);
        Assert.Same(q.From("city-a"), q.Selected()); // road 142 now beats world 152.80

        f.Manifest.Parameters.ImportTariffs.Clear();
        var without = f.Quote();
        Assert.Same(without.World(), without.Selected()); // without the tariff the world (140) wins
    }

    [Fact]
    public void G04_specific_tariff_adds_a_fixed_amount()
    {
        Assert.Equal(145, WithTariff(0, specific: 5).Quote().World().LandedPrice!.Value, 9);
        Assert.Equal(177, WithTariff(25, specific: 5).Quote().World().LandedPrice!.Value, 9);
    }

    [Fact]
    public void Tariff_on_another_resource_changes_nothing()
    {
        Assert.Equal(Q.Decision(Fixture.GoldenBasic().Quote()), Q.Decision(WithTariff(50, resource: "Food").Quote()));
    }

    [Fact]
    public void Invalid_tariffs_are_rejected()
    {
        var f = Fixture.GoldenBasic();
        f.Manifest.Parameters.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", AdValoremPercent = -1 });
        f.Manifest.Parameters.ImportTariffs.Add(new ImportTariff { ResourceId = "Steel", SpecificPerUnit = double.NaN });
        var problems = Assert.Throws<RegionStateException>(() => f.Quote()).Problems;

        Assert.Contains(problems, x => x.Contains("adValoremPercent"));
        Assert.Contains(problems, x => x.Contains("specificPerUnit"));
        Assert.Contains(problems, x => x.Contains("more than one tariff"));
    }
}
