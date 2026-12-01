using ECommons.ExcelServices;
using Xunit;
using static Questionable.Controller.Steps.Shared.CraftPlan;

namespace Questionable.Tests.Steps;

public sealed class CraftPlanTests
{
    // Lance (1) = 2 Ingot (2, BSM 10) + 1 Leather (3, LTW 10) + 1 Log (4); Ingot = 3 Ore (5); Leather = 1 Hide (6).
    private static readonly Dictionary<uint, Recipe[]> Book = new()
    {
        [1] = [new(Job.CRP, 10, 1, [(2, 2), (3, 1), (4, 1)])],
        [2] = [new(Job.BSM, 10, 1, [(5, 3)])],
        [3] = [new(Job.LTW, 10, 1, [(6, 1)])],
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

    private static Material Only(List<Material> plan, uint itemId) => Assert.Single(plan, x => x.ItemId == itemId);

    [Fact]
    public void NothingOwned_ExpandsToRawItems()
    {
        var plan = Make([(1, 1)], Job.CRP, With(gatherable: [4, 5], vendor: [6]), true);
        Assert.Equal((6, ESource.Gathering), (Only(plan, 5).Amount, Only(plan, 5).Source));
        Assert.Equal(ESource.Vendor, Only(plan, 6).Source);
        Assert.Equal(ESource.Gathering, Only(plan, 4).Source);
        Assert.Equal(3, plan.Count);
    }

    [Fact]
    public void OwnedIntermediate_SkipsItsMaterials()
    {
        var plan = Make([(1, 1)], Job.CRP, With(owned: new() { [2] = 2, [3] = 1, [4] = 1 }), true);
        Assert.Empty(plan);
    }

    [Fact]
    public void LowCrafterLevel_BuysTheIntermediate()
    {
        var plan = Make([(1, 1)], Job.CRP,
            With(level: job => job == Job.BSM ? 5 : 100, vendor: [2, 4, 6]), true);
        Assert.Equal((2, ESource.Vendor), (Only(plan, 2).Amount, Only(plan, 2).Source));
        Assert.DoesNotContain(plan, x => x.ItemId == 5);
    }

    [Fact]
    public void Retainers_GoFirstThenVendor()
    {
        var plan = Make([(1, 1)], Job.CRP,
            With(owned: new() { [5] = 1 }, retainers: new() { [5] = 2 }, vendor: [5, 4, 6]), true);
        Material fromRetainers = Assert.Single(plan, x => x is { ItemId: 5, Source: ESource.Retainers });
        Material bought = Assert.Single(plan, x => x is { ItemId: 5, Source: ESource.Vendor });
        Assert.Equal(2, fromRetainers.Amount);
        Assert.Equal((3, 6), (bought.Amount, bought.Total));
    }

    [Fact]
    public void NoList_IntermediatesAreRaw()
    {
        var plan = Make([(1, 1)], Job.CRP, With(vendor: [2, 3, 4]), false);
        Assert.Equal([2u, 3u, 4u], plan.Select(x => x.ItemId).Order());
    }

    [Theory]
    [InlineData(10, 6)]
    [InlineData(5, 1)]
    [InlineData(1, 1)]
    [InlineData(51, 51)]
    public void UnlockLevel_FollowsLogBands(int recipe, int unlock) =>
        Assert.Equal(unlock, UnlockLevel(recipe));

    [Fact]
    public void Unobtainable_IsMissing() =>
        Assert.Equal(ESource.Missing, Only(Make([(1, 1)], Job.CRP, With(), true), 6).Source);

    [Fact]
    public void SharedOwnedItem_CountsOnce()
    {
        var plan = Make([(2, 1), (2, 1)], Job.BSM, With(owned: new() { [5] = 4 }, vendor: [5]), true);
        Assert.Equal((2, 6), (Only(plan, 5).Amount, Only(plan, 5).Total));
    }

    [Fact]
    public void Yield_RoundsRunsUp()
    {
        var book = new Dictionary<uint, Recipe[]> { [7] = [new(Job.CUL, 1, 3, [(8, 1)])] };
        var sources = With(vendor: [8]) with { Recipes = id => book.TryGetValue(id, out var r) ? r : [] };
        Assert.Equal(2, Only(Make([(7, 4)], Job.CUL, sources, true), 8).Amount);
    }
}
