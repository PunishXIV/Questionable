using ECommons.ExcelServices;

namespace Questionable.Controller.Steps.Shared;

internal static class CraftPlan
{
    internal sealed record Recipe(uint RecipeId, Job Job, int Level, int Yield, (uint ItemId, int Amount)[] Ingredients);

    internal sealed record Sources(
        Func<uint, int> Owned,
        Func<uint, IReadOnlyList<Recipe>> Recipes,
        Func<Job, int> Level,
        Func<uint, int> InRetainers,
        Func<uint, bool> SoldForGil,
        Func<uint, bool> Gatherable);

    internal enum ESource
    {
        Retainers,
        Vendor,
        Gathering,
        Missing,
    }

    internal sealed record Material(uint ItemId, int Amount, int Total, ESource Source);

    internal sealed record Step(uint ItemId, uint RecipeId, int Runs, int Yield);

    internal sealed record Result(List<Material> Materials, List<Step> Crafts);

    private const int MaxDepth = 8;

    internal static int UnlockLevel(int recipeLevel) => recipeLevel <= 1 ? 1 : (recipeLevel - 1) / 5 * 5 + 1;

    internal static Result Make(IEnumerable<(uint ItemId, int Missing)> targets, Job preferredJob, Sources sources)
    {
        Dictionary<uint, int> used = [];
        Dictionary<uint, int> stored = [];
        Dictionary<uint, int> raw = [];
        Dictionary<uint, int> spare = [];
        List<Step> crafts = [];
        foreach ((uint itemId, int missing) in targets.Where(x => x.Missing > 0))
            Craft(itemId, missing, 0);

        List<Material> plan = [];
        foreach ((uint itemId, int amount) in raw)
        {
            int rest = amount - FromRetainers(itemId, amount);
            if (rest <= 0)
                continue;

            ESource source = sources.SoldForGil(itemId) ? ESource.Vendor
                : sources.Gatherable(itemId) ? ESource.Gathering
                : ESource.Missing;
            plan.Add(new(itemId, rest, sources.Owned(itemId) + stored.GetValueOrDefault(itemId) + rest, source));
        }

        return new([.. stored.Select(x => new Material(x.Key, x.Value, sources.Owned(x.Key) + x.Value, ESource.Retainers)), .. plan], crafts);

        int FromRetainers(uint itemId, int amount)
        {
            int take = Math.Min(amount, sources.InRetainers(itemId) - stored.GetValueOrDefault(itemId));
            if (take <= 0)
                return 0;

            stored[itemId] = stored.GetValueOrDefault(itemId) + take;
            return take;
        }

        void Need(uint itemId, int amount, int depth)
        {
            int free = Math.Max(0, sources.Owned(itemId) - used.GetValueOrDefault(itemId));
            int take = Math.Min(free, amount);
            used[itemId] = used.GetValueOrDefault(itemId) + take;
            int missing = amount - take;
            int leftover = Math.Min(missing, spare.GetValueOrDefault(itemId));
            spare[itemId] = spare.GetValueOrDefault(itemId) - leftover;
            missing -= leftover;
            if (missing > 0)
                missing -= FromRetainers(itemId, missing);
            if (missing > 0)
                Craft(itemId, missing, depth);
        }

        void Craft(uint itemId, int amount, int depth)
        {
            Recipe? recipe = depth < MaxDepth ? Pick(sources.Recipes(itemId)) : null;
            if (recipe == null)
            {
                raw[itemId] = raw.GetValueOrDefault(itemId) + amount;
                return;
            }

            int yield = Math.Max(1, recipe.Yield);
            int runs = (amount + yield - 1) / yield;
            foreach ((uint ingredient, int perRun) in recipe.Ingredients.Where(x => x.ItemId != 0 && x.Amount > 0))
                Need(ingredient, runs * perRun, depth + 1);

            spare[itemId] = spare.GetValueOrDefault(itemId) + runs * yield - amount;
            // Extra runs go last: parts they need may only just have been added (268).
            if (crafts.Count > 0 && crafts[^1].ItemId == itemId)
                crafts[^1] = crafts[^1] with { Runs = crafts[^1].Runs + runs };
            else
                crafts.Add(new(itemId, recipe.RecipeId, runs, yield));
        }

        Recipe? Pick(IReadOnlyList<Recipe> recipes)
        {
            List<Recipe> craftable = [.. recipes.Where(x => sources.Level(x.Job) >= UnlockLevel(x.Level))];
            return craftable.FirstOrDefault(x => x.Job == preferredJob) ?? craftable.FirstOrDefault();
        }
    }
}
