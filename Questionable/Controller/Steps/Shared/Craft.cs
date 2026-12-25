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

    internal static QuestStep? MaterialsGiver(Quest quest, byte craftSequence) =>
        quest.AllSequences()
            .Where(x => x.Sequence < craftSequence)
            .SelectMany(x => x.Steps)
            .LastOrDefault(x => x is { InteractionType: EInteractionType.Interact, DataId: not null });

    // Handing the quest in yourself takes the crafted items (580).
    internal static bool MovedOn(byte? startSequence, byte? sequence) => startSequence != null && sequence != startSequence;

    internal static LocalText? ShortReason(string item, int freeSlots, IReadOnlyList<CraftingItem> targets,
        Func<CraftingItem, int> countItems) =>
        freeSlots == 0
            ? _LE("Your inventory is full, so Artisan can't craft {0}. Make room, then restart Questionable.", item)
            : targets.Any(x => x.Quality == EItemQuality.HQ && countItems(x) < x.ItemCount) &&
              AreItemsSatisfied([.. targets.Select(x => x with { Quality = EItemQuality.Any })], countItems)
                ? _LE("{0} didn't come out high quality, and this quest needs that. Better gear, food or Artisan's solver settings help, or craft it by hand.", item)
                : null;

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

    internal static Dictionary<uint, int> Demand(IReadOnlyList<Need> crafts)
    {
        Dictionary<uint, int> needed = [];
        for (int i = crafts.Count - 1; i >= 0; i--)
        {
            Need craft = crafts[i];
            int wanted = needed.TryGetValue(craft.ItemId, out int later) ? Math.Min(craft.Count, later) : craft.Count;
            int missing = Math.Max(0, wanted - craft.Owned);
            int perCraft = Math.Max(1, craft.Yield);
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
            throw new NeedsPlayerException(_LE("Artisan has a stop request while a duty, a queue or its own list or Endurance is active; finish or cancel that, then restart Questionable"));
        if (status == ArtisanStatus.Paused)
            throw new NeedsPlayerException(_LE("Artisan's crafting list is paused; resume or cancel it, then restart Questionable"));
    }

    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    // Artisan isn't idle for a moment after a quest dialog.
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
            throw new TaskException(_LE("Artisan stayed {0} for 30 seconds; turn off Endurance or its list, then restart Questionable", status));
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
        bool Crafted = false,
        bool Readied = false,
        bool Restocked = false) : ITask
    {
        public uint? ItemId => Step.ItemId;
        public int? ItemCount => Step.ItemCount;
        public override string ToString() => Part is { } part ? $"Craft({part.ItemCount}x {part.ItemId})" : $"Craft({ItemCount}x {ItemId})";
    }

    internal static NeedsPlayerException ArtisanMissing() => NeedsPlayerException.PluginMissing("Artisan", _LE("crafting"));

    internal static bool IsQuestObjectiveMet(Task task, bool questComplete, QuestProgressInfo? questWork) =>
        QuestWorkUtils.HasCompletionFlags(task.Step.CompletionQuestVariablesFlags) &&
        (questComplete || questWork != null &&
            (questWork.Sequence > task.Sequence ||
             questWork.Sequence == task.Sequence && QuestWorkUtils.Matches(task.Step.CompletionQuestVariablesFlags, questWork)));

    internal static IReadOnlyList<CraftingItem> GetItemTargets(Task task)
    {
        if (task.ItemId is null or 0 || task.ItemCount is null or <= 0)
            throw new TaskException(_LE("Craft requires both an item ID and a positive item count"));
        return [QuestCraftingRequirements.ResolveItem(task.Quest.Id,
            new CraftingItem(task.ItemId.Value, task.ItemCount.Value, task.Step.ItemQuality))];
    }

    internal static bool AreItemsSatisfied(IReadOnlyList<CraftingItem> targets, Func<CraftingItem, int> countItems) =>
        targets.Count > 0 && targets.All(item => countItems(item) >= item.ItemCount);

    internal static int GetCraftCount(int remainingItems, int yield)
    {
        if (remainingItems <= 0 || yield <= 0)
            throw new TaskException(_LE("Craft quantity and recipe yield must be positive"));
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
                    throw new NeedsPlayerException(_LE("Artisan work remained queued without starting for 15 seconds; cancel queued work manually before restarting"));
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
                throw new TaskException(_LE("Artisan stopped without meeting the craft count/quality or quest objective"));
            }
            if (elapsed >= StartTimeout)
                throw new NeedsPlayerException(_LE("Artisan did not start within 15 seconds and the craft objective is unmet; check for queued work before restarting"));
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
        MogVaultIpc mogVault,
        AutoRetainerIpc autoRetainer,
        Configuration configuration,
        ClassJobUtils classJobUtils,
        GameFunctions gameFunctions) : TaskExecutor<Task>, ITaskExecutor.IStoppable, ITaskExecutor.IExtraTaskCreator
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
        private byte? _startSequence;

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

            bool questMaterials = Task.Quest.Info.AlliedSociety == EAlliedSociety.Ixal &&
                                  questFunctions.HasCraftMaterials(Task.ItemId!.Value);
            IReadOnlyList<CraftingItem>? listTargets = questMaterials ? null : CraftingBatch.Resolve(Task, requiredItemIds);
            if (!questMaterials && ((listTargets != null && AreItemsSatisfied(listTargets, CountInInventory)) || IsObjectiveMet()))
            {
                logger.LogInformation("Craft objective is already met for {QuestId}", Task.Quest.Id);
                return false;
            }

            bool single = Task.Try > 0 || questMaterials ||
                          Task.Quest.Info.AlliedSociety != EAlliedSociety.None || listTargets is not { Count: > 1 };
            IReadOnlyList<CraftingItem> targets = single ? _itemTargets : listTargets ?? _itemTargets;
            if (targets.Count == 0)
                throw new TaskException(_LE("This craft step names no item and the quest has no known required items"));

            if (!questMaterials && Task.Try == 0 && PlanMaterials(targets, single ? Task.ItemId : null) is { } next)
            {
                _fetch = next;
                return true;
            }

            if (!single)
                throw new TaskException(_LE("Artisan crafted every part, but {0} still isn't in the inventory", Names(targets.Select(x => (x.ItemId, x.ItemCount)))));

            RecipeLookup recipeLookup = dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(Task.ItemId!.Value) ??
                                         throw new TaskException(_LE("Item {0} is not craftable", Task.ItemId));
            QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(Task.Quest.Id);
            PlayerState* playerState = PlayerState.Instance();
            if (playerState == null)
                throw new TaskException(_LE("Player state is unavailable; cannot select a crafting job"));
            Job job = questWork != null && questWork.ClassJob.IsCrafter()
                ? questWork.ClassJob
                : (Job)playerState->CurrentClassJobId;
            uint recipeId = SelectRecipe(job, [.. recipeLookup.ByCrafter().Select(x => x.RowId)]);

            if (recipeId == 0)
                throw new TaskException(_LE("Unable to determine recipe for item {0}", Task.ItemId));

            Recipe recipe = dataManager.GetExcelSheet<Recipe>().GetRowOrDefault(recipeId) ??
                            throw new TaskException(_LE("Recipe {0} does not exist", recipeId));
            _recipe = recipe;
            if (!Task.Readied && Requirements(recipe) is { } fetch)
            {
                _fetch = fetch;
                _next = Task with { Readied = true };
                return true;
            }
            if (recipe.StatusRequired.RowId != 0 && !gameFunctions.HasStatus(recipe.StatusRequired.RowId))
                throw new NeedsPlayerException(_LE("Crafting {0} needs the {1} status, and talking to the quest NPC didn't give it back. Get it from them, then press Start.",
                    ItemName(), recipe.StatusRequired.ValueNullable?.Name.ExtractText() ?? recipe.StatusRequired.RowId.ToString(CultureInfo.InvariantCulture)));
            if (Task.Try > 0 && MaterialCount(recipe) == 0)
                throw new NeedsPlayerException(_LE("Got no new materials for {0} from the quest NPC; craft it by hand, then restart Questionable.", ItemName()));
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
            CheckArmoury(recipe, crafts, Task.ItemId!.Value);
            logger.LogInformation(
                "Starting craft for item {ItemId} with recipe {RecipeId} for {RemainingItemCount} items (quality: {Quality}, in inventory: {InventoryCount})",
                Task.ItemId, recipeId, remainingItemCount, target.Quality, startingItemCount);
            ArtisanStartResult result = artisanIpc.CraftItem(checked((ushort)recipeId), crafts);
            if (result == ArtisanStartResult.Unavailable)
                throw ArtisanMissing();
            if (result != ArtisanStartResult.Sent)
                throw new TaskException(_LE("Failed to send Artisan recipe {0} ({1}); check Artisan before restarting", recipeId, result));

            return StartTracking();
        }

        private bool StartTracking()
        {
            _startSequence = QuestSequence;
            // Artisan has no cancel for just our work.
            _elapsed.Restart();
            _operationId = state.Id ??
                throw new TaskException(_LE("Crafting work was not tracked; check Artisan before restarting"));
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
                throw new TaskException(state.Block ?? _LE("Artisan is no longer crafting for Questionable"));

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
                finished = _progress.Update(status, MovedOn(_startSequence, QuestSequence) || IsObjectiveMet(), _elapsed.Elapsed);
            }
            catch (TaskException) when (_progress.StoppedShort)
            {
                bool retries = RetriesCraft(Task.Quest.Info.AlliedSociety, _recipe != null);
                int freeSlots = Inventory.FreeSlots();
                if (retries && freeSlots > 0)
                    return RetryCraft();

                string item = dataManager.ItemName(_itemTargets.Count > 0 ? _itemTargets[0].ItemId : Task.ItemId!.Value);
                if (ShortReason(item, freeSlots, _itemTargets, CountInInventory) is not { } reason)
                    throw;

                state.TryComplete(_operationId);
                throw new NeedsPlayerException(reason);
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
                    ? _LE("Couldn't make a high-quality {0} in {1} tries; this quest needs one. Better gear, food or Artisan's solver settings help, or craft it by hand.", name, Task.Try + 1)
                    : _LE("Couldn't make enough {0} in {1} tries; craft the rest by hand, then restart Questionable.", name, Task.Try + 1));

            _giver = MaterialCount(_recipe!.Value) > 0 ? null : MaterialsGiver(Task.Quest, Task.Sequence);
            if (_giver == null && MaterialCount(_recipe.Value) == 0)
                throw new NeedsPlayerException(hq
                    ? _LE("Couldn't make a high-quality {0}, and there are no materials for another try; this quest needs one, craft it by hand.", name)
                    : _LE("Couldn't make enough {0}, and there are no materials for another try; craft the rest by hand.", name));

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
            Dictionary<Job, short> levels = classJobUtils.GetJobGearSets(combatOnly: false)
                .GroupBy(x => x.ClassJob).ToDictionary(x => x.Key, x => x.First().Level);
            Func<Job, int> level = x => levels.GetValueOrDefault(x);
            // AutoRetainer only opens the bell on the home world.
            bool useRetainers = !Task.Restocked && SummoningBell.CanRestock && ECommons.GameHelpers.Player.IsInHomeWorld && autoRetainer.CanWithdraw;
            CraftPlan.Result result = CraftPlan.Make(
                targets.Select(x => (x.ItemId, x.ItemCount - CountInInventory(x))), job, new(
                    Owned, itemId => Recipes(dataManager, itemId), level, itemId => useRetainers ? mogVault.InRetainers(itemId) : 0,
                    itemId => shopData.IsSoldForGil(itemId, x => questFunctions.IsQuestComplete(QuestId.FromRowId(x))),
                    itemId => gatherChill.CanGather(itemId) && gatheringData.CanReach(itemId, level)));
            List<CraftPlan.Material> plan = result.Materials;
            if (plan.Count == 0)
                return CraftParts(targets, result.Crafts, craftedHere);

            string goal = Names(targets.Select(x => (x.ItemId, x.ItemCount)));
            List<CraftPlan.Material> missing = [.. plan.Where(x => x.Source == CraftPlan.ESource.Missing)];
            if (missing.Count > 0)
                throw new NeedsPlayerException(_LE("Crafting {0} still needs {1}, which Questionable can't buy or gather. Bring them, then restart Questionable.", goal, Names(missing.Select(x => (x.ItemId, x.Amount)))));
            if (Task.Prepared)
                throw new NeedsPlayerException(_LE("Crafting {0} is still short of {1} after fetching materials. Bring them, then restart Questionable.", goal, Names(plan.Select(x => (x.ItemId, x.Amount)))));

            logger.LogInformation("Fetching materials for {Goal}: {Plan}", goal,
                string.Join(", ", plan.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Amount}x {x.ItemId} ({x.Source})"))));
            chatGui.Print(_LF("Getting materials for {0} first.", goal), CommandHandler.MessageTag, CommandHandler.TagColor);

            (uint ItemId, int Amount)[] fromRetainers =
                [.. plan.Where(x => x.Source == CraftPlan.ESource.Retainers).Select(x => (x.ItemId, x.Amount))];
            if (fromRetainers.Length > 0)
            {
                _next = Task with { Restocked = true };
                return
                [
                    SummoningBell.GoTo(configuration.General.RetainerBell, out uint[] bellIds),
                    new SummoningBell.Restock(bellIds, fromRetainers),
                    new SummoningBell.RestockDone(),
                ];
            }

            List<ITask> tasks = [];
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
                throw new TaskException(_LE("Artisan didn't make {0}", Names(parts.Select(x => (x.ItemId, x.Runs * x.Yield)))));

            logger.LogInformation("Crafting parts one at a time: {Parts}",
                string.Join(", ", parts.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Runs}x recipe {x.RecipeId} ({x.ItemId})"))));
            _next = Task with { Prepared = true, Crafted = true };
            List<ITask> tasks = [];
            foreach (CraftPlan.Step step in parts)
            {
                CraftingItem part = new(step.ItemId, 0, targets.FirstOrDefault(t => t.ItemId == step.ItemId)?.Quality ?? EItemQuality.Any);
                // Artisan reports Busy for a moment after the previous part (1998).
                tasks.Add(new WaitTask());
                tasks.Add(new Task(Task.Quest, Task.Sequence, Task.Step,
                    Part: part with { ItemCount = step.Runs * step.Yield }, PartRecipe: step.RecipeId));
            }

            return tasks;
        }

        private bool StartPart(CraftingItem part)
        {
            // Counted at start: earlier parts may have used some of this item since the plan was made (295).
            int owned = CountInInventory(part);
            part = part with { ItemCount = owned + part.ItemCount };
            _itemTargets = [part];
            _requireObjective = true;
            _previousCounts = [owned];

            Recipe recipe = dataManager.GetExcelSheet<Recipe>().GetRowOrDefault(Task.PartRecipe) ??
                            throw new TaskException(_LE("Recipe {0} does not exist", Task.PartRecipe));
            int crafts = GetCraftCount(part.ItemCount - _previousCounts[0], recipe.AmountResult);
            CheckArmoury(recipe, crafts, part.ItemId);
            logger.LogInformation("Crafting {Crafts}x recipe {RecipeId} for item {ItemId}", crafts, Task.PartRecipe, part.ItemId);
            ArtisanStartResult result = artisanIpc.CraftItem(checked((ushort)Task.PartRecipe), crafts);
            if (result == ArtisanStartResult.Unavailable)
                throw ArtisanMissing();
            if (result != ArtisanStartResult.Sent)
                throw new TaskException(_LE("Failed to send Artisan recipe {0} ({1}); check Artisan before restarting", Task.PartRecipe, result));
            return StartTracking();
        }

        private string Names(IEnumerable<(uint ItemId, int Amount)> items) =>
            string.Join(", ", items.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Amount} {dataManager.ItemName(x.ItemId)}")));

        private string ItemName() => dataManager.ItemName(Task.ItemId!.Value);

        // Ixal recipes need gloves and a status from the quest NPC, or Artisan can't craft them.
        private List<ITask>? Requirements(Recipe recipe)
        {
            List<ITask> tasks = [];
            uint gear = recipe.ItemRequired.RowId;
            if (gear != 0 && !Owns(gear))
            {
                logger.LogInformation("Buying {Gear} for {Item}", gear, Task.ItemId);
                tasks.Add(new Purchase.BuyTask(gear, 1));
            }

            if (recipe.StatusRequired.RowId != 0 && !gameFunctions.HasStatus(recipe.StatusRequired.RowId) &&
                MaterialsGiver(Task.Quest, Task.Sequence) is { DataId: { } npc } giver)
            {
                logger.LogInformation("Status {Status} is missing, talking to {Npc} again", recipe.StatusRequired.RowId, npc);
                tasks.Add(new Travel.Task(giver.TerritoryId, giver.Position, npc));
                tasks.Add(new Interact.Task(npc, Task.Quest, EInteractionType.None, SkipMarkerCheck: true));
            }

            return tasks.Count > 0 ? tasks : null;
        }

        private static unsafe bool Owns(uint itemId)
        {
            InventoryManager* inventory = InventoryManager.Instance();
            return inventory != null &&
                   inventory->GetInventoryItemCount(itemId, isHq: false, checkEquipped: true, checkArmory: true) +
                   inventory->GetInventoryItemCount(itemId, isHq: true, checkEquipped: true, checkArmory: true) > 0;
        }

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

        private byte? QuestSequence => questFunctions.GetQuestProgressInfo(Task.Quest.Id)?.Sequence;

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
            throw new NeedsPlayerException(_LE("Crafting {0} needs {1} more. Bring them, for example from your retainers, then restart Questionable.", target, names));
        }

        // The game doesn't craft with gear from the Armoury Chest (300).
        internal static List<(uint ItemId, int Missing)> OnlyInArmoury(IEnumerable<(uint ItemId, int Amount)> ingredients,
            int crafts, Func<uint, int> carried, Func<uint, int> owned) =>
        [
            .. ingredients
                .Where(x => x.ItemId > 19 && x.Amount > 0 && owned(x.ItemId) > carried(x.ItemId))
                .Select(x => (x.ItemId, x.Amount * crafts - carried(x.ItemId)))
                .Where(x => x.Item2 > 0)
        ];

        private void CheckArmoury(Recipe recipe, int crafts, uint itemId)
        {
            var stuck = OnlyInArmoury(
                Enumerable.Range(0, recipe.Ingredient.Count).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i])),
                crafts, id => Inventory.Count(id, armoury: false), Owned);
            if (stuck.Count == 0)
                return;

            string names = Names(stuck.Select(x => (x.ItemId, x.Missing)));
            string target = dataManager.ItemName(itemId);
            throw new NeedsPlayerException(_LE("Crafting {0} uses {1}, but the game only takes it from your inventory. Move it out of your Armoury Chest, then restart Questionable.", target, names));
        }

        private static int MaterialCrafts(Recipe recipe) =>
            MaterialCount(recipe) is > 0 and var crafts
                ? crafts
                : throw new TaskException(_LE("The quest's craft materials are gone; check your inventory before restarting"));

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
                throw new TaskException(_LE("Inventory is unavailable; cannot verify the craft objective"));
            return Inventory.Count(item.ItemId, item.Quality, collectables: true);
        }

        public override bool ShouldInterruptOnDamage() => false;
    }
}
