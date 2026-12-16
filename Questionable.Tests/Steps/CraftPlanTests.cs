using ECommons.ExcelServices;
using Xunit;
using static Questionable.Controller.Steps.Shared.CraftPlan;

namespace Questionable.Tests.Steps;

public sealed class CraftPlanTests
{
    // Lance (1) = 2 Ingot (2) + 1 Leather (3) + 1 Log (4); Ingot = 3 Ore (5); Leather = 1 Hide (6).
    private static readonly Dictionary<uint, Recipe[]> Book = new()
    {
        [1] = [new(101, Job.CRP, 10, 1, [(2, 2), (3, 1), (4, 1)])],
        [2] = [new(102, Job.BSM, 10, 1, [(5, 3)])],
        [3] = [new(103, Job.LTW, 10, 1, [(6, 1)])],
    };

    private static Sources With(
        Dictionary<uint, int>? owned = null,
        Func<Job, int>? level = null,
        Dictionary<uint, int>? retainers = null,
        uint[]? vendor = null,
        uint[]? gatherable = null) => new(
        id => owned?.GetValueOrDefault(id) ?? 0,
        id => Book.TryGetValue(id, out var r) ? r : [],
        level ?? (_ => 100),
        id => retainers?.GetValueOrDefault(id) ?? 0,
        id => vendor?.Contains(id) ?? false,
        id => gatherable?.Contains(id) ?? false);

    private static Material Only(Result plan, uint itemId) => Assert.Single(plan.Materials, x => x.ItemId == itemId);

    [Fact]
    public void NothingOwned_ExpandsToRawItems()
    {
        var plan = Make([(1, 1)], Job.CRP, With(gatherable: [4, 5], vendor: [6]));
        Assert.Equal((6, ESource.Gathering), (Only(plan, 5).Amount, Only(plan, 5).Source));
        Assert.Equal(ESource.Vendor, Only(plan, 6).Source);
        Assert.Equal(ESource.Gathering, Only(plan, 4).Source);
        Assert.Equal(3, plan.Materials.Count);
    }

    [Fact]
    public void Crafts_PartsBeforeTarget()
    {
        var plan = Make([(1, 1)], Job.CRP, With());
        Assert.Equal([2u, 3u, 1u], plan.Crafts.Select(x => x.ItemId));
        Assert.Equal([102u, 103u, 101u], plan.Crafts.Select(x => x.RecipeId));
        Assert.Equal(2, plan.Crafts[0].Runs);
    }

    [Fact]
    public void OwnedIntermediate_SkipsItsMaterials()
    {
        var plan = Make([(1, 1)], Job.CRP, With(owned: new() { [2] = 2, [3] = 1, [4] = 1 }));
        Assert.Empty(plan.Materials);
        Assert.Equal([1u], plan.Crafts.Select(x => x.ItemId));
    }

    [Fact]
    public void LowCrafterLevel_BuysTheIntermediate()
    {
        var plan = Make([(1, 1)], Job.CRP, With(level: job => job == Job.BSM ? 5 : 100, vendor: [2, 4, 6]));
        Assert.Equal((2, ESource.Vendor), (Only(plan, 2).Amount, Only(plan, 2).Source));
        Assert.DoesNotContain(plan.Materials, x => x.ItemId == 5);
        Assert.DoesNotContain(plan.Crafts, x => x.ItemId == 2);
    }

    [Fact]
    public void Retainers_GoFirstThenVendor()
    {
        var plan = Make([(1, 1)], Job.CRP,
            With(owned: new() { [5] = 1 }, retainers: new() { [5] = 2 }, vendor: [5, 4, 6]));
        Material fromRetainers = Assert.Single(plan.Materials, x => x is { ItemId: 5, Source: ESource.Retainers });
        Material bought = Assert.Single(plan.Materials, x => x is { ItemId: 5, Source: ESource.Vendor });
        Assert.Equal(2, fromRetainers.Amount);
        Assert.Equal((3, 6), (bought.Amount, bought.Total));
    }

    [Fact]
    public void RetainerParts_SkipTheirMaterials()
    {
        var plan = Make([(1, 1)], Job.CRP, With(retainers: new() { [2] = 5, [3] = 1 }, vendor: [4]));
        Assert.Equal((2, ESource.Retainers), (Only(plan, 2).Amount, Only(plan, 2).Source));
        Assert.Equal((1, ESource.Retainers), (Only(plan, 3).Amount, Only(plan, 3).Source));
        Assert.DoesNotContain(plan.Materials, x => x.ItemId is 5 or 6);
        Assert.Equal([1u], plan.Crafts.Select(x => x.ItemId));
    }

    [Fact]
    public void TooFewRetainerParts_CraftsTheRest()
    {
        var plan = Make([(1, 1)], Job.CRP, With(retainers: new() { [2] = 1 }, vendor: [4, 5, 6]));
        Assert.Equal(1, Only(plan, 2).Amount);
        Assert.Equal(3, Only(plan, 5).Amount);
        Assert.Equal(1, Assert.Single(plan.Crafts, x => x.ItemId == 2).Runs);
    }

    [Fact]
    public void SharedRetainerPart_CountsOnce()
    {
        var plan = Make([(1, 1), (1, 1)], Job.CRP, With(retainers: new() { [2] = 3 }, vendor: [4, 5, 6]));
        Assert.Equal(3, Only(plan, 2).Amount);
        Assert.Equal(1, Assert.Single(plan.Crafts, x => x.ItemId == 2).Runs);
    }

    [Fact]
    public void QuestItem_IsNotTakenFromRetainers() =>
        Assert.DoesNotContain(Make([(1, 1)], Job.CRP, With(retainers: new() { [1] = 1 })).Materials, x => x.ItemId == 1);

    [Theory]
    [InlineData(10, 6)]
    [InlineData(5, 1)]
    [InlineData(1, 1)]
    [InlineData(51, 51)]
    public void UnlockLevel_FollowsLogBands(int recipe, int unlock) =>
        Assert.Equal(unlock, UnlockLevel(recipe));

    [Fact]
    public void Unobtainable_IsMissing() =>
        Assert.Equal(ESource.Missing, Only(Make([(1, 1)], Job.CRP, With()), 6).Source);

    [Fact]
    public void SharedOwnedItem_CountsOnce()
    {
        var plan = Make([(2, 1), (2, 1)], Job.BSM, With(owned: new() { [5] = 4 }, vendor: [5]));
        Assert.Equal((2, 6), (Only(plan, 5).Amount, Only(plan, 5).Total));
        Assert.Equal(2, Assert.Single(plan.Crafts).Runs);
    }

    // Tart (10) = 1 Dough (12); Fish (11) = 1 Dough + 1 Salt (13); Dough = 1 Salt; Salt = 1 Rock (14).
    private static Sources Bakery(int doughYield) => With(owned: new() { [13] = 1 }, vendor: [14]) with
    {
        Recipes = id => id switch
        {
            10 => [new(110, Job.CUL, 1, 1, [(12, 1)])],
            11 => [new(111, Job.CUL, 1, 1, [(12, 1), (13, 1)])],
            12 => [new(112, Job.CUL, 1, doughYield, [(13, 1)])],
            13 => [new(113, Job.CUL, 1, 6, [(14, 1)])],
            _ => [],
        },
    };

    [Fact]
    public void SharedPart_UsesLeftovers()
    {
        var plan = Make([(10, 1), (11, 1)], Job.CUL, Bakery(doughYield: 6));
        Assert.Equal(1, Assert.Single(plan.Crafts, x => x.ItemId == 12).Runs);
        Assert.Equal([12u, 10u, 13u, 11u], plan.Crafts.Select(x => x.ItemId));
    }

    [Fact]
    public void ExtraRuns_ComeAfterTheirParts() =>
        Assert.Equal([12u, 10u, 13u, 12u, 11u], Make([(10, 1), (11, 1)], Job.CUL, Bakery(doughYield: 1)).Crafts.Select(x => x.ItemId));

    [Fact]
    public void Yield_RoundsRunsUp()
    {
        var book = new Dictionary<uint, Recipe[]> { [7] = [new(107, Job.CUL, 1, 3, [(8, 1)])] };
        var sources = With(vendor: [8]) with { Recipes = id => book.TryGetValue(id, out var r) ? r : [] };
        var plan = Make([(7, 4)], Job.CUL, sources);
        Assert.Equal(2, Only(plan, 8).Amount);
        Assert.Equal((2, 3), (plan.Crafts[0].Runs, plan.Crafts[0].Yield));
    }
}
