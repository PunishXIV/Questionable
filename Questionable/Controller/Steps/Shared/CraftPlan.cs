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

    // Total is what the player should own afterwards: Knightshopper and Gather & Chill both fetch only the gap.
    internal sealed record Material(uint ItemId, int Amount, int Total, ESource Source);

    internal sealed record Step(uint ItemId, uint RecipeId, int Runs, int Yield);

    // Crafts are in the order Artisan must make them: parts before what they go into.
    internal sealed record Result(List<Material> Materials, List<Step> Crafts);

    private const int MaxDepth = 8;

    // Recipes unlock in five-level bands, as in the crafting log.
    internal static int UnlockLevel(int recipeLevel) => recipeLevel <= 1 ? 1 : (recipeLevel - 1) / 5 * 5 + 1;

    internal static Result Make(IEnumerable<(uint ItemId, int Missing)> targets, Job preferredJob, Sources sources)
    {
        Dictionary<uint, int> used = [];
        Dictionary<uint, int> raw = [];
        List<Step> crafts = [];
        foreach ((uint itemId, int missing) in targets.Where(x => x.Missing > 0))
            Craft(itemId, missing, 0);

        List<Material> plan = [];
        foreach ((uint itemId, int amount) in raw)
        {
            int total = sources.Owned(itemId) + amount;
            int fromRetainers = Math.Min(amount, Math.Max(0, sources.InRetainers(itemId)));
            if (fromRetainers > 0)
                plan.Add(new(itemId, fromRetainers, total - amount + fromRetainers, ESource.Retainers));

            int rest = amount - fromRetainers;
            if (rest <= 0)
                continue;

            ESource source = sources.SoldForGil(itemId) ? ESource.Vendor
                : sources.Gatherable(itemId) ? ESource.Gathering
                : ESource.Missing;
            plan.Add(new(itemId, rest, total, source));
        }

        return new(plan, crafts);

        void Need(uint itemId, int amount, int depth)
        {
            int free = Math.Max(0, sources.Owned(itemId) - used.GetValueOrDefault(itemId));
            int take = Math.Min(free, amount);
            used[itemId] = used.GetValueOrDefault(itemId) + take;
            if (amount - take > 0)
                Craft(itemId, amount - take, depth);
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

            int index = crafts.FindIndex(x => x.ItemId == itemId);
            if (index < 0)
                crafts.Add(new(itemId, recipe.RecipeId, runs, yield));
            else
                crafts[index] = crafts[index] with { Runs = crafts[index].Runs + runs };
        }

        Recipe? Pick(IReadOnlyList<Recipe> recipes)
        {
            List<Recipe> craftable = [.. recipes.Where(x => sources.Level(x.Job) >= UnlockLevel(x.Level))];
            return craftable.FirstOrDefault(x => x.Job == preferredJob) ?? craftable.FirstOrDefault();
        }
    }
}
