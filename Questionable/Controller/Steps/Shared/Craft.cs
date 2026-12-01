using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using Questionable.Controller.Steps.Interactions;
using Questionable.Controller.Steps.Movement;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Controller.Steps.Shared;

internal static class Craft
{
    internal sealed class Factory(IDataManager dataManager, ILogger<Factory> logger) : ITaskFactory
    {
        public IEnumerable<ITask> CreateAllTasks(Quest quest, QuestSequence sequence, QuestStep step)
        {
            if (step.InteractionType != EInteractionType.Craft)
                return [];

            if (Needs(dataManager, sequence.Steps.SkipWhile(x => x != step)) is { } crafts && PartDone(crafts))
            {
                logger.LogInformation("Not crafting {ItemId}: the crafts after it don't need more", step.ItemId);
                return [];
            }

            return
            [
                new MountStep.UnmountTask(),
                new WaitTask(),
                new Task(quest, sequence.Sequence, step)
            ];
        }
    }

    internal const int MaxRetries = 10;

    // Society crafts: the NPC that handed out the quest's materials hands them out again (Yok Huy 5348).
    internal static QuestStep? MaterialsGiver(Quest quest, byte craftSequence) =>
        quest.AllSequences()
            .Where(x => x.Sequence < craftSequence)
            .SelectMany(x => x.Steps)
            .LastOrDefault(x => x is { InteractionType: EInteractionType.Interact, DataId: not null });

    internal static bool RetriesCraft(EAlliedSociety society, bool fromRecipe) =>
        society != EAlliedSociety.None && fromRecipe;

    internal sealed record Need(uint ItemId, int Count, int Owned, int Yield, (uint ItemId, int Amount)[] Ingredients);

    internal static List<Need>? Needs(IDataManager dataManager, IEnumerable<QuestStep> steps)
    {
        List<Need> crafts = [];
        foreach (QuestStep craft in steps.Where(x => x.InteractionType == EInteractionType.Craft))
        {
            if (craft is not { ItemId: { } itemId, ItemCount: { } count } ||
                dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup ||
                FirstRecipe(lookup) is not { } recipe)
                return null;

            crafts.Add(new(itemId, count, Owned(itemId), recipe.AmountResult,
                [.. Enumerable.Range(0, 6).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i]))]));
        }

        return crafts.Count == 0 ? null : crafts;
    }

    // A part a later craft uses is only needed as far as that craft still needs it, so a finished item needs nothing.
    internal static Dictionary<uint, int> Demand(IReadOnlyList<Need> crafts)
    {
        Dictionary<uint, int> needed = [];
        for (int i = crafts.Count - 1; i >= 0; i--)
        {
            Need craft = crafts[i];
            int wanted = needed.TryGetValue(craft.ItemId, out int later) ? Math.Min(craft.Count, later) : craft.Count;
            int missing = Math.Max(0, wanted - craft.Owned);
            int perCraft = Math.Max(1, craft.Yield);
            // A zero entry still marks the part as used, so a finished item needs none of it.
            int runs = (missing + perCraft - 1) / perCraft;
            foreach (var (itemId, amount) in craft.Ingredients.Where(x => x.ItemId != 0 && x.Amount > 0))
                needed[itemId] = needed.GetValueOrDefault(itemId) + runs * amount;
        }

        return needed;
    }

    internal static bool PartDone(IReadOnlyList<Need> crafts) =>
        Demand([.. crafts.Skip(1)]).TryGetValue(crafts[0].ItemId, out int later) && later <= crafts[0].Owned;

    internal static IReadOnlyList<CraftPlan.Recipe> Recipes(IDataManager dataManager, uint itemId) =>
        dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup
            ? []
            : [.. lookup.ByCrafter()
                .Where(x => x.RowId != 0)
                .Select(x => x.ValueNullable)
                .OfType<Recipe>()
                .Select(x => new CraftPlan.Recipe(x.RowId, (Job)(x.CraftType.RowId + (uint)Job.CRP), x.RecipeLevelTable.Value.ClassJobLevel,
                    x.AmountResult, [.. Enumerable.Range(0, x.Ingredient.Count).Select(i => (x.Ingredient[i].RowId, (int)x.AmountIngredient[i]))]))];

    private static Recipe? FirstRecipe(RecipeLookup lookup) =>
        lookup.ByCrafter()
        .Where(x => x.RowId != 0)
        .Select(x => x.ValueNullable)
        .FirstOrDefault(x => x != null);

    private static int Owned(uint itemId) => Inventory.Count(itemId);

    internal sealed record WaitTask : ITask
    {
        public override string ToString() => "Wait(Artisan)";
    }

    internal static void ThrowIfHeld(ArtisanStatus status)
    {
        if (status == ArtisanStatus.Stopped)
            throw new NeedsPlayerException("Artisan has a stop request while a duty, a queue or its own list or Endurance is active; finish or cancel that, then restart Questionable");
        if (status == ArtisanStatus.Paused)
            throw new NeedsPlayerException("Artisan's crafting list is paused; resume or cancel it, then restart Questionable");
    }

    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    // Artisan isn't idle for a moment after a quest dialog, or while it solves a recipe another plugin just opened.
    internal static bool IsSettled(ArtisanStatus status, ref TimeSpan? idleSince, TimeSpan elapsed)
    {
        ThrowIfHeld(status);
        if (status == ArtisanStatus.Unavailable)
            return true;
        if (status == ArtisanStatus.Idle)
        {
            idleSince ??= elapsed;
            if (elapsed - idleSince.Value >= SettleTime)
                return true;
        }
        else
            idleSince = null;

        if (elapsed >= WaitTimeout)
            throw new TaskException($"Artisan stayed {status} for 30 seconds; turn off Endurance or its list, then restart Questionable");
        return false;
    }

    internal sealed class WaitExecutor(ArtisanIpc artisanIpc, ILogger<WaitExecutor> logger) : TaskExecutor<WaitTask>
    {
        private readonly Stopwatch _elapsed = new();
        private TimeSpan? _idleSince;
        private ArtisanStatus? _lastStatus;

        protected override bool Start()
        {
            _elapsed.Restart();
            _idleSince = null;
            _lastStatus = null;
            return true;
        }

        public override ETaskResult Update()
        {
            ArtisanStatus status = artisanIpc.GetStatus();
            if (status == ArtisanStatus.Stopped && artisanIpc.TryClearLeftoverStop())
                status = artisanIpc.GetStatus();
            if (status != _lastStatus && status != ArtisanStatus.Idle)
                logger.LogInformation("Waiting for Artisan to finish ({Status}) before crafting", status);
            _lastStatus = status;
            return IsSettled(status, ref _idleSince, _elapsed.Elapsed) ? ETaskResult.TaskComplete : ETaskResult.StillRunning;
        }

        public override bool ShouldInterruptOnDamage() => false;
    }

    internal sealed record Task
    (
        Quest Quest,
        byte Sequence,
        QuestStep Step,
        int Try = 0,
        bool Prepared = false,
        CraftingItem? Part = null,
        uint PartRecipe = 0,
        bool Crafted = false) : ITask
    {
        public uint? ItemId => Step.ItemId;
        public int? ItemCount => Step.ItemCount;
        public override string ToString() => Part is { } part ? $"Craft({part.ItemCount}x {part.ItemId})" : $"Craft({ItemCount}x {ItemId})";
    }

    internal static NeedsPlayerException ArtisanMissing() => NeedsPlayerException.PluginMissing("Artisan", "crafting");

    internal static bool IsQuestObjectiveMet(Task task, bool questComplete, QuestProgressInfo? questWork) =>
        QuestWorkUtils.HasCompletionFlags(task.Step.CompletionQuestVariablesFlags) &&
        (questComplete || questWork != null &&
            (questWork.Sequence > task.Sequence ||
             questWork.Sequence == task.Sequence && QuestWorkUtils.Matches(task.Step.CompletionQuestVariablesFlags, questWork)));

    internal static IReadOnlyList<CraftingItem> GetItemTargets(Task task)
    {
        if (task.ItemId is null or 0 || task.ItemCount is null or <= 0)
            throw new TaskException("Craft requires both an item ID and a positive item count");
        return [QuestCraftingRequirements.ResolveItem(task.Quest.Id,
            new CraftingItem(task.ItemId.Value, task.ItemCount.Value, task.Step.ItemQuality))];
    }

    internal static bool AreItemsSatisfied(IReadOnlyList<CraftingItem> targets, Func<CraftingItem, int> countItems) =>
        targets.Count > 0 && targets.All(item => countItems(item) >= item.ItemCount);

    internal static int GetCraftCount(int remainingItems, int yield)
    {
        if (remainingItems <= 0 || yield <= 0)
            throw new TaskException("Craft quantity and recipe yield must be positive");
        return 1 + (remainingItems - 1) / yield;
    }

    internal static uint SelectRecipe(Job job, IReadOnlyList<uint> recipes)
    {
        int index = (int)job - (int)Job.CRP;
        return index >= 0 && index < recipes.Count && recipes[index] != 0
            ? recipes[index]
            : recipes.FirstOrDefault(x => x != 0);
    }


    internal sealed class Progress(ArtisanStatus initialStatus, bool requireObjective = true)
    {
        internal static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);
        internal static readonly TimeSpan IdleGrace = TimeSpan.FromSeconds(2);
        private bool _observedBusy = initialStatus == ArtisanStatus.Busy;
        private TimeSpan? _idleSince;

        public bool StoppedShort { get; private set; }

        public bool Update(ArtisanStatus status, bool objectiveMet, TimeSpan elapsed)
        {
            ThrowIfHeld(status);

            if (status == ArtisanStatus.Busy)
            {
                _observedBusy = true;
                _idleSince = null;
                return false;
            }

            if (status == ArtisanStatus.Queued)
            {
                _idleSince = null;
                if (!_observedBusy && elapsed >= StartTimeout)
                    throw new NeedsPlayerException("Artisan work remained queued without starting for 15 seconds; cancel queued work manually before restarting");
                return false;
            }

            _idleSince ??= elapsed;
            if (elapsed - _idleSince.Value < IdleGrace)
                return false;
            if (requireObjective ? objectiveMet : _observedBusy)
                return true;
            if (_observedBusy)
            {
                StoppedShort = true;
                throw new TaskException("Artisan stopped without meeting the craft count/quality or quest objective");
            }
            if (elapsed >= StartTimeout)
                throw new NeedsPlayerException("Artisan did not start within 15 seconds and the craft objective is unmet; check for queued work before restarting");
            return false;
        }
    }

    internal sealed class Executor
    (
        IDataManager dataManager,
        ArtisanIpc artisanIpc,
        ILogger<Executor> logger,
        QuestFunctions questFunctions,
        CraftingState state,
        IChatGui chatGui,
        ShopData shopData,
        GatheringData gatheringData,
        GatherChillIpc gatherChill,
        Configuration configuration,
        ClassJobUtils classJobUtils) : TaskExecutor<Task>, ITaskExecutor.IStoppable, ITaskExecutor.IExtraTaskCreator
    {
        private Recipe? _recipe;
        private QuestStep? _giver;
        private List<ITask>? _fetch;
        private Task? _next;
        private bool _requireObjective;
        private IReadOnlyList<CraftingItem> _itemTargets = [];
        private int[] _previousCounts = [];
        private Progress _progress = null!;
        private readonly Stopwatch _elapsed = new();
        private Guid? _operationId;

        protected override unsafe bool Start()
        {
            if (Task.Part is { } part)
                return StartPart(part);

            _itemTargets = GetItemTargets(Task);
            _requireObjective = _itemTargets.Count > 0 || QuestWorkUtils.HasCompletionFlags(Task.Step.CompletionQuestVariablesFlags);
            _previousCounts = _itemTargets.Select(CountInInventory).ToArray();
            IReadOnlySet<uint>? requiredItemIds = null;
            if (Task.Quest.Id is QuestId questId &&
                dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(questId.Value + 65536u) is { } questRow)
            {
                requiredItemIds = QuestCraftingRequirements.GetRequiredItemIds(questRow.QuestParams
                    .Select(x => (x.ScriptInstruction.ExtractText(), x.ScriptArg)));
            }

            // Quest-given materials (Ixal) mean the craft is still due; items left from an abandoned attempt don't count.
            bool questMaterials = Task.Quest.Info.AlliedSociety == EAlliedSociety.Ixal &&
                                  questFunctions.HasCraftMaterials(Task.ItemId!.Value);
            IReadOnlyList<CraftingItem>? listTargets = questMaterials ? null : CraftingBatch.Resolve(Task, requiredItemIds);
            if (!questMaterials && ((listTargets != null && AreItemsSatisfied(listTargets, CountInInventory)) || IsObjectiveMet()))
            {
                logger.LogInformation("Craft objective is already met for {QuestId}", Task.Quest.Id);
                return false;
            }

            // The step's own item keeps the recipe path below, which owns HQ retries and quest-given materials.
            bool single = Task.Try > 0 || questMaterials ||
                          Task.Quest.Info.AlliedSociety != EAlliedSociety.None || listTargets is not { Count: > 1 };
            IReadOnlyList<CraftingItem> targets = single ? _itemTargets : listTargets ?? _itemTargets;
            if (targets.Count == 0)
                throw new TaskException("This craft step names no item and the quest has no known required items");

            if (!questMaterials && Task.Try == 0 && PlanMaterials(targets, single ? Task.ItemId : null) is { } next)
            {
                _fetch = next;
                return true;
            }

            if (!single)
                throw new TaskException(string.Create(CultureInfo.InvariantCulture,
                    $"Artisan crafted every part, but {Names(targets.Select(x => (x.ItemId, x.ItemCount)))} still isn't in the inventory"));

            RecipeLookup recipeLookup = dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(Task.ItemId!.Value) ??
                                         throw new TaskException($"Item {Task.ItemId} is not craftable");
            QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(Task.Quest.Id);
            PlayerState* playerState = PlayerState.Instance();
            if (playerState == null)
                throw new TaskException("Player state is unavailable; cannot select a crafting job");
            Job job = questWork != null && questWork.ClassJob.IsCrafter()
                ? questWork.ClassJob
                : (Job)playerState->CurrentClassJobId;
            uint recipeId = SelectRecipe(job, [.. recipeLookup.ByCrafter().Select(x => x.RowId)]);

            if (recipeId == 0)
                throw new TaskException($"Unable to determine recipe for item {Task.ItemId}");

            Recipe recipe = dataManager.GetExcelSheet<Recipe>().GetRowOrDefault(recipeId) ??
                            throw new TaskException($"Recipe {recipeId} does not exist");
            _recipe = recipe;
            if (Task.Try > 0 && MaterialCount(recipe) == 0)
                throw new NeedsPlayerException($"Got no new materials for {ItemName()} from the quest NPC; craft it by hand, then restart Questionable.");
            CraftingItem target = _itemTargets.Single();
            int startingItemCount = _previousCounts[0];
            int crafts;
            if (questMaterials)
            {
                crafts = Math.Min(MaterialCrafts(recipe), GetCraftCount(target.ItemCount, recipe.AmountResult));
                target = target with { ItemCount = startingItemCount + crafts * recipe.AmountResult };
                _itemTargets = [target];
            }
            else
                crafts = GetCraftCount(target.ItemCount - startingItemCount, recipe.AmountResult);

            int remainingItemCount = target.ItemCount - startingItemCount;
            CheckCrystals(recipe, crafts);
            logger.LogInformation(
                "Starting craft for item {ItemId} with recipe {RecipeId} for {RemainingItemCount} items (quality: {Quality}, in inventory: {InventoryCount})",
                Task.ItemId, recipeId, remainingItemCount, target.Quality, startingItemCount);
            ArtisanStartResult result = artisanIpc.CraftItem(checked((ushort)recipeId), crafts);
            if (result == ArtisanStartResult.Unavailable)
                throw ArtisanMissing();
            if (result != ArtisanStartResult.Sent)
                throw new TaskException($"Failed to send Artisan recipe {recipeId} ({result}); check Artisan before restarting");

            return StartTracking();
        }

        private bool StartTracking()
        {
            // IsBusy includes queued startup/cleanup. SetStopRequest only pauses lists; Artisan has no cancel for just our work.
            _elapsed.Restart();
            _operationId = state.Id ??
                throw new TaskException("Crafting work was not tracked; check Artisan before restarting");
            ArtisanStatus status = artisanIpc.GetStatus();
            state.ObserveStatus(status);
            _progress = new Progress(status, _requireObjective);
            if (_requireObjective)
                logger.LogInformation("Artisan request sent; waiting for activity and verified craft output");
            else
                logger.LogWarning("Legacy list-only craft for {QuestId} has no item target or completion flags; waiting for Artisan to start and then go idle, but outputs cannot be verified", Task.Quest.Id);
            return true;
        }

        public override unsafe ETaskResult Update()
        {
            if (_fetch != null)
                return ETaskResult.CreateNewTasks;

            ArtisanStatus status = artisanIpc.GetStatus();
            state.ObserveStatus(status);
            if (!state.CanContinue(_operationId))
                throw new TaskException(state.BlockReason ?? "Artisan is no longer crafting for Questionable");

            for (int i = 0; i < _itemTargets.Count; ++i)
            {
                CraftingItem item = _itemTargets[i];
                int currentCount = CountInInventory(item);
                if (currentCount != _previousCounts[i])
                {
                    logger.LogInformation("Craft progress for item {ItemId}: {Current}/{Target} (quality: {Quality})",
                        item.ItemId, currentCount, item.ItemCount, item.Quality);
                    _previousCounts[i] = currentCount;
                }
            }

            bool finished;
            try
            {
                finished = _progress.Update(status, IsObjectiveMet(), _elapsed.Elapsed);
            }
            catch (TaskException) when (_progress.StoppedShort && RetriesCraft(Task.Quest.Info.AlliedSociety, _recipe != null))
            {
                return RetryCraft();
            }

            if (finished)
            {
                if (_requireObjective)
                    logger.LogInformation("Craft objective met for {QuestId}, closing crafting window", Task.Quest.Id);
                else
                    logger.LogInformation("Legacy Artisan list finished for {QuestId}; outputs remain unverified, closing crafting window", Task.Quest.Id);
                if (CloseCraftingLog() && state.TryComplete(_operationId))
                    return ETaskResult.TaskComplete;
            }

            return ETaskResult.StillRunning;
        }

        public void StopNow() => state.Abandon(_operationId);

        private ETaskResult RetryCraft()
        {
            string name = ItemName();
            bool hq = _itemTargets.Any(x => x.Quality == EItemQuality.HQ);
            if (Task.Try >= MaxRetries)
                throw new NeedsPlayerException(hq
                    ? string.Create(CultureInfo.InvariantCulture, $"Couldn't make a high-quality {name} in {Task.Try + 1} tries; this quest needs one. Better gear, food or Artisan's solver settings help, or craft it by hand.")
                    : string.Create(CultureInfo.InvariantCulture, $"Couldn't make enough {name} in {Task.Try + 1} tries; craft the rest by hand, then restart Questionable."));

            _giver = MaterialCount(_recipe!.Value) > 0 ? null : MaterialsGiver(Task.Quest, Task.Sequence);
            if (_giver == null && MaterialCount(_recipe.Value) == 0)
                throw new NeedsPlayerException(hq
                    ? $"Couldn't make a high-quality {name}, and there are no materials for another try; this quest needs one, craft it by hand."
                    : $"Couldn't make enough {name}, and there are no materials for another try; craft the rest by hand.");

            CloseCraftingLog();
            if (!state.TryComplete(_operationId))
                state.Abandon(_operationId);
            logger.LogInformation("{Item} came out short (HQ needed: {Hq}), crafting again (try {Try} of {Max}, new materials from {Giver})",
                name, hq, Task.Try + 2, MaxRetries + 1, _giver?.DataId);
            chatGui.Print(hq
                    ? _LF("{0} wasn't high quality; crafting it again (try {1} of {2}).", name, Task.Try + 2, MaxRetries + 1)
                    : _LF("Artisan made too few {0}; crafting again (try {1} of {2}).", name, Task.Try + 2, MaxRetries + 1),
                CommandHandler.MessageTag, CommandHandler.TagColor);
            return ETaskResult.CreateNewTasks;
        }

        public IEnumerable<ITask> CreateExtraTasks()
        {
            if (_fetch != null)
                return [.. _fetch, new MountStep.UnmountTask(), new WaitTask(), _next!];

            Task next = Task with { Try = Task.Try + 1 };
            if (_giver is not { DataId: { } npc } giver)
                return [new WaitTask(), next];

            return
            [
                new Travel.Task(giver.TerritoryId, giver.Position, npc),
                new Interact.Task(npc, Task.Quest, EInteractionType.None, SkipMarkerCheck: true),
                new MountStep.UnmountTask(),
                new WaitTask(),
                next,
            ];
        }

        private unsafe List<ITask>? PlanMaterials(IReadOnlyList<CraftingItem> targets, uint? craftedHere)
        {
            QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(Task.Quest.Id);
            PlayerState* playerState = PlayerState.Instance();
            Job job = questWork != null && questWork.ClassJob.IsCrafter() ? questWork.ClassJob
                : playerState != null ? (Job)playerState->CurrentClassJobId : Job.ADV;
            // Artisan and Gather & Chill switch jobs through gearsets, so a job without one can't make or gather anything.
            Dictionary<Job, short> levels = classJobUtils.GetJobGearSets(combatOnly: false)
                .GroupBy(x => x.ClassJob).ToDictionary(x => x.Key, x => x.First().Level);
            Func<Job, int> level = x => levels.GetValueOrDefault(x);
            CraftPlan.Result result = CraftPlan.Make(
                targets.Select(x => (x.ItemId, x.ItemCount - CountInInventory(x))), job, new(
                    Owned, itemId => Recipes(dataManager, itemId), level, artisanIpc.RetainerItemCount,
                    shopData.IsSoldForGil, itemId => gatherChill.CanGather(itemId) && gatheringData.CanReach(itemId, level)));
            List<CraftPlan.Material> plan = result.Materials;
            if (plan.Count == 0)
                return CraftParts(targets, result.Crafts, craftedHere);

            string goal = Names(targets.Select(x => (x.ItemId, x.ItemCount)));
            List<CraftPlan.Material> missing = [.. plan.Where(x => x.Source == CraftPlan.ESource.Missing)];
            if (missing.Count > 0)
                throw new NeedsPlayerException($"Crafting {goal} still needs {Names(missing.Select(x => (x.ItemId, x.Amount)))}, which Questionable can't buy or gather. Bring them, then restart Questionable.");
            if (Task.Prepared)
                throw new NeedsPlayerException($"Crafting {goal} is still short of {Names(plan.Select(x => (x.ItemId, x.Amount)))} after fetching materials. Bring them, then restart Questionable.");

            logger.LogInformation("Fetching materials for {Goal}: {Plan}", goal,
                string.Join(", ", plan.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Amount}x {x.ItemId} ({x.Source})"))));
            chatGui.Print(_LF("Getting materials for {0} first.", goal), CommandHandler.MessageTag, CommandHandler.TagColor);

            List<ITask> tasks = [];
            (uint ItemId, int Amount)[] fromRetainers =
                [.. plan.Where(x => x.Source == CraftPlan.ESource.Retainers).Select(x => (x.ItemId, x.Amount))];
            if (fromRetainers.Length > 0)
            {
                tasks.Add(SummoningBell.GoTo(configuration.General.RetainerBell, out uint[] bellIds));
                tasks.Add(new SummoningBell.Restock(bellIds, fromRetainers));
            }

            foreach (CraftPlan.Material material in plan.Where(x => x.Source == CraftPlan.ESource.Vendor))
                tasks.Add(new Purchase.BuyTask(material.ItemId, material.Total));
            foreach (CraftPlan.Material material in plan.Where(x => x.Source == CraftPlan.ESource.Gathering))
            {
                tasks.Add(new Gather.Task(new GatheredItem { ItemId = material.ItemId, ItemCount = material.Total }));
                tasks.Add(new WaitAtEnd.WaitDelay());
            }

            _next = Task with { Prepared = true };
            return tasks;
        }

        private List<ITask>? CraftParts(IReadOnlyList<CraftingItem> targets, List<CraftPlan.Step> crafts, uint? craftedHere)
        {
            List<CraftPlan.Step> parts = [.. crafts.Where(x => x.ItemId != craftedHere)];
            if (parts.Count == 0)
                return null;
            if (Task.Crafted)
                throw new TaskException(string.Create(CultureInfo.InvariantCulture,
                    $"Artisan didn't make {Names(parts.Select(x => (x.ItemId, x.Runs * x.Yield)))}"));

            logger.LogInformation("Crafting parts one at a time: {Parts}",
                string.Join(", ", parts.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Runs}x recipe {x.RecipeId} ({x.ItemId})"))));
            _next = Task with { Prepared = true, Crafted = true };
            List<ITask> tasks = [];
            foreach (CraftPlan.Step step in parts)
            {
                CraftingItem part = new(step.ItemId, 0, targets.FirstOrDefault(t => t.ItemId == step.ItemId)?.Quality ?? EItemQuality.Any);
                tasks.Add(new Task(Task.Quest, Task.Sequence, Task.Step,
                    Part: part with { ItemCount = CountInInventory(part) + step.Runs * step.Yield }, PartRecipe: step.RecipeId));
            }

            return tasks;
        }

        // One planned item: Artisan makes the given recipe until the inventory holds the part's total.
        private bool StartPart(CraftingItem part)
        {
            _itemTargets = [part];
            _requireObjective = true;
            _previousCounts = [CountInInventory(part)];
            if (_previousCounts[0] >= part.ItemCount)
                return false;

            Recipe recipe = dataManager.GetExcelSheet<Recipe>().GetRowOrDefault(Task.PartRecipe) ??
                            throw new TaskException($"Recipe {Task.PartRecipe} does not exist");
            int crafts = GetCraftCount(part.ItemCount - _previousCounts[0], recipe.AmountResult);
            logger.LogInformation("Crafting {Crafts}x recipe {RecipeId} for item {ItemId}", crafts, Task.PartRecipe, part.ItemId);
            ArtisanStartResult result = artisanIpc.CraftItem(checked((ushort)Task.PartRecipe), crafts);
            if (result == ArtisanStartResult.Unavailable)
                throw ArtisanMissing();
            if (result != ArtisanStartResult.Sent)
                throw new TaskException($"Failed to send Artisan recipe {Task.PartRecipe} ({result}); check Artisan before restarting");
            return StartTracking();
        }

        private string Names(IEnumerable<(uint ItemId, int Amount)> items) =>
            string.Join(", ", items.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Amount} {dataManager.ItemName(x.ItemId)}")));

        private string ItemName() => dataManager.ItemName(Task.ItemId!.Value);

        private static unsafe bool CloseCraftingLog()
        {
            AgentRecipeNote* agentRecipeNote = AgentRecipeNote.Instance();
            if (agentRecipeNote != null && agentRecipeNote->IsAgentActive())
            {
                uint addonId = agentRecipeNote->GetAddonId();
                if (addonId == 0)
                    return false;

                AtkUnitBase* addon = AtkStage.Instance()->RaptureAtkUnitManager->GetAddonById((ushort)addonId);
                if (addon != null)
                {
                    addon->FireCallbackInt(-1);
                    return true;
                }
            }

            return true;
        }

        private bool IsObjectiveMet()
        {
            if (_itemTargets.Count > 0)
                return AreItemsSatisfied(_itemTargets, CountInInventory);
            if (!_requireObjective)
                return false;
            QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(Task.Quest.Id);
            return IsQuestObjectiveMet(Task, questFunctions.IsQuestComplete(Task.Quest.Id), questWork);
        }

        internal static List<(uint ItemId, int Missing)> MissingCrystals(IEnumerable<(uint ItemId, int Amount)> ingredients,
            int crafts, Func<uint, int> owned) =>
        [
            .. ingredients
                .Where(x => x.ItemId is >= 2 and <= 19 && x.Amount > 0)
                .GroupBy(x => x.ItemId)
                .Select(x => (x.Key, x.Sum(y => y.Amount) * crafts - owned(x.Key)))
                .Where(x => x.Item2 > 0)
        ];

        private void CheckCrystals(Recipe recipe, int crafts)
        {
            var missing = MissingCrystals(
                Enumerable.Range(0, recipe.Ingredient.Count).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i])),
                crafts, id => Inventory.Count(id, EItemQuality.NQ, equipped: true));
            if (missing.Count == 0)
                return;

            string names = Names(missing.Select(x => (x.ItemId, x.Missing)));
            string target = ItemName();
            throw new NeedsPlayerException($"Crafting {target} needs {names} more. Bring them, for example from your retainers, then restart Questionable.");
        }

        private static int MaterialCrafts(Recipe recipe) =>
            MaterialCount(recipe) is > 0 and var crafts
                ? crafts
                : throw new TaskException("The quest's craft materials are gone; check your inventory before restarting");

        private static int MaterialCount(Recipe recipe)
        {
            int crafts = int.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                uint ingredient = recipe.Ingredient[i].RowId;
                byte amount = recipe.AmountIngredient[i];
                if (ingredient == 0 || amount == 0)
                    continue;
                int owned = Inventory.Count(ingredient);
                crafts = Math.Min(crafts, owned / amount);
            }

            return crafts == int.MaxValue ? 0 : crafts;
        }

        private static unsafe int CountInInventory(CraftingItem item)
        {
            if (InventoryManager.Instance() == null)
                throw new TaskException("Inventory is unavailable; cannot verify the craft objective");
            return Inventory.Count(item.ItemId, item.Quality, collectables: true);
        }

        // On a crafting class combat doesn't make sense, and we can't change classes in combat.
        public override bool ShouldInterruptOnDamage() => false;
    }
}
