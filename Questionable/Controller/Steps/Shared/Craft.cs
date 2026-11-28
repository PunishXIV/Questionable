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

    // Null when a craft has no item or recipe; then every step runs as the path says.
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

    private static Recipe? FirstRecipe(RecipeLookup lookup) =>
        ((RowRef<Recipe>[])[lookup.CRP, lookup.BSM, lookup.ARM, lookup.GSM, lookup.LTW, lookup.WVR, lookup.ALC, lookup.CUL])
        .Where(x => x.RowId != 0)
        .Select(x => x.ValueNullable)
        .FirstOrDefault(x => x != null);

    private static unsafe int Owned(uint itemId)
    {
        InventoryManager* inventory = InventoryManager.Instance();
        return inventory == null
            ? 0
            : inventory->GetInventoryItemCount(itemId, checkEquipped: false) +
              inventory->GetInventoryItemCount(itemId, isHq: true, checkEquipped: false);
    }

    internal sealed record WaitTask : ITask
    {
        public override string ToString() => "Wait(Artisan)";
    }

    internal static void ThrowIfHeld(ArtisanStatus status)
    {
        if (status == ArtisanStatus.Stopped)
            throw new NeedsPlayerException("Artisan has a stop request; reload Artisan or turn on \"Resume Endurance and unpause lists when done\" in its settings, then restart Questionable");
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
            if (status == ArtisanStatus.Stopped && artisanIpc.TryClearDutyStop())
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
        int Try = 0) : ITask
    {
        public uint? ItemId => Step.ItemId;
        public int? ItemCount => Step.ItemCount;
        public override string ToString() => $"Craft({ItemCount}x {ItemId})";
    }

    internal static bool HasItemTarget(Task task)
    {
        if (task.ItemId.HasValue || task.ItemCount.HasValue)
        {
            if (task.ItemId is null or 0 || task.ItemCount is null or <= 0)
                throw new TaskException("Craft requires both an item ID and a positive item count");
            return true;
        }

        // Legacy class-quest paths rely on built-in lists without declaring their outputs.
        if (task.Quest.Id is not QuestId)
            throw new TaskException("Artisan list-only crafting requires a normal quest ID");
        return false;
    }

    internal static NeedsPlayerException ArtisanMissing() =>
        new("Crafting needs Artisan, and it isn't responding. Install, enable or update it, then restart Questionable.");

    internal static bool IsQuestObjectiveMet(Task task, bool questComplete, QuestProgressInfo? questWork) =>
        QuestWorkUtils.HasCompletionFlags(task.Step.CompletionQuestVariablesFlags) &&
        (questComplete || questWork != null &&
            (questWork.Sequence > task.Sequence ||
             questWork.Sequence == task.Sequence && QuestWorkUtils.Matches(task.Step.CompletionQuestVariablesFlags, questWork)));

    internal static IReadOnlyList<CraftingItem> GetItemTargets(Task task) => HasItemTarget(task)
        ? [QuestCraftingRequirements.ResolveItem(task.Quest.Id,
            new CraftingItem(task.ItemId!.Value, task.ItemCount!.Value, task.Step.ItemQuality))]
        : QuestCraftingRequirements.GetLegacyItems(task.Quest.Id, task.Sequence);

    internal static bool AreItemsSatisfied(IReadOnlyList<CraftingItem> targets, Func<CraftingItem, int> countItems) =>
        targets.Count > 0 && targets.All(item => countItems(item) >= item.ItemCount);

    internal static bool TryStartQuestList(ArtisanIpc artisanIpc, ElementId questId,
        uint? itemId = null, IReadOnlySet<uint>? requiredItemIds = null)
    {
        if (questId is not QuestId)
            throw new TaskException("Artisan quest lists require a normal quest ID");

        // A full list may consume an explicitly requested intermediate (e.g. Natron in CUL 268).
        if (itemId.HasValue && (requiredItemIds is not { Count: > 0 } || !requiredItemIds.Contains(itemId.Value)))
            return false;

        ArtisanStartResult result = artisanIpc.CraftList(questId.Value.ToInt() + 65536);
        return result switch
        {
            ArtisanStartResult.Sent => true,
            ArtisanStartResult.MissingList => false,
            ArtisanStartResult.Unavailable => throw ArtisanMissing(),
            _ => throw new TaskException($"Artisan didn't accept the crafting list ({result})."),
        };
    }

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

    internal static int CountMatchingItems(EItemQuality quality, int normal, int high, int collectable) => quality switch
    {
        EItemQuality.NQ => normal,
        EItemQuality.HQ => high,
        EItemQuality.Any => normal + high + collectable,
        _ => throw new TaskException($"Unsupported craft item quality {quality}"),
    };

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
                throw new TaskException("Artisan did not start within 15 seconds and the craft objective is unmet; check for queued work before restarting");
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
        IChatGui chatGui) : TaskExecutor<Task>, ITaskExecutor.IStoppable, ITaskExecutor.IExtraTaskCreator
    {
        private Recipe? _recipe;
        private QuestStep? _giver;
        private bool _requireObjective;
        private IReadOnlyList<CraftingItem> _itemTargets = [];
        private int[] _previousCounts = [];
        private Progress _progress = null!;
        private readonly Stopwatch _elapsed = new();
        private Guid? _operationId;

        protected override unsafe bool Start()
        {
            bool hasItemTarget = HasItemTarget(Task);
            _itemTargets = GetItemTargets(Task);
            _requireObjective = _itemTargets.Count > 0 || QuestWorkUtils.HasCompletionFlags(Task.Step.CompletionQuestVariablesFlags);
            _previousCounts = _itemTargets.Select(CountInInventory).ToArray();
            IReadOnlySet<uint>? requiredItemIds = null;
            if (hasItemTarget && Task.Quest.Id is QuestId questId &&
                dataManager.GetExcelSheet<Lumina.Excel.Sheets.Quest>().GetRowOrDefault(questId.Value + 65536u) is { } questRow)
            {
                requiredItemIds = QuestCraftingRequirements.GetRequiredItemIds(questRow.QuestParams
                    .Select(x => (x.ScriptInstruction.ExtractText(), x.ScriptArg)));
            }

            // Quest-given materials (Ixal) mean the craft is still due; items left from an abandoned attempt don't count.
            bool questMaterials = hasItemTarget && Task.Quest.Info.AlliedSociety == EAlliedSociety.Ixal &&
                                  questFunctions.HasCraftMaterials(Task.ItemId!.Value);
            IReadOnlyList<CraftingItem>? listTargets = questMaterials ? null : CraftingBatch.Resolve(Task, requiredItemIds);
            if (!questMaterials && ((listTargets != null && AreItemsSatisfied(listTargets, CountInInventory)) || IsObjectiveMet()))
            {
                logger.LogInformation("Craft objective is already met for {QuestId}", Task.Quest.Id);
                return false;
            }

            if (!hasItemTarget && questFunctions.GetQuestProgressInfo(Task.Quest.Id) == null)
                throw new TaskException("Quest state is unavailable; cannot verify this Artisan list's objective");

            if (listTargets != null)
            {
                int[] listCounts = listTargets.Select(CountInInventory).ToArray();
                bool listRequiresObjective = listTargets.Count > 0 || QuestWorkUtils.HasCompletionFlags(Task.Step.CompletionQuestVariablesFlags);
                if (TryStartQuestList(artisanIpc, Task.Quest.Id, Task.ItemId, requiredItemIds))
                {
                    _itemTargets = listTargets;
                    _previousCounts = listCounts;
                    _requireObjective = listRequiresObjective;
                    return StartTracking();
                }
            }

            if (!hasItemTarget)
                throw new TaskException("Artisan has no list for this quest and no item target is available for recipe fallback");

            RecipeLookup recipeLookup = dataManager.GetExcelSheet<RecipeLookup>().GetRowOrDefault(Task.ItemId!.Value) ??
                                         throw new TaskException($"Item {Task.ItemId} is not craftable");
            QuestProgressInfo? questWork = questFunctions.GetQuestProgressInfo(Task.Quest.Id);
            PlayerState* playerState = PlayerState.Instance();
            if (playerState == null)
                throw new TaskException("Player state is unavailable; cannot select a crafting job");
            Job job = questWork != null && questWork.ClassJob.IsCrafter()
                ? questWork.ClassJob
                : (Job)playerState->CurrentClassJobId;
            uint recipeId = SelectRecipe(job,
            [
                recipeLookup.CRP.RowId,
                recipeLookup.BSM.RowId,
                recipeLookup.ARM.RowId,
                recipeLookup.GSM.RowId,
                recipeLookup.LTW.RowId,
                recipeLookup.WVR.RowId,
                recipeLookup.ALC.RowId,
                recipeLookup.CUL.RowId,
            ]);

            if (recipeId == 0)
                throw new TaskException($"Unable to determine recipe for item {Task.ItemId}");

            Recipe recipe = dataManager.GetExcelSheet<Recipe>().GetRowOrDefault(recipeId) ??
                            throw new TaskException($"Recipe {recipeId} does not exist");
            _recipe = recipe;
            if (Task.Try > 0 && MaterialCount(recipe) == 0)
                throw new TaskException($"Got no new materials for {ItemName()} from the quest NPC; craft it by hand, then restart Questionable.");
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
                throw new TaskException("Artisan work was not tracked; check Artisan before restarting");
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
                throw new TaskException(hq
                    ? string.Create(CultureInfo.InvariantCulture, $"Couldn't make a high-quality {name} in {Task.Try + 1} tries; this quest needs one. Better gear, food or Artisan's solver settings help, or craft it by hand.")
                    : string.Create(CultureInfo.InvariantCulture, $"Couldn't make enough {name} in {Task.Try + 1} tries; craft the rest by hand, then restart Questionable."));

            _giver = MaterialCount(_recipe!.Value) > 0 ? null : MaterialsGiver(Task.Quest, Task.Sequence);
            if (_giver == null && MaterialCount(_recipe.Value) == 0)
                throw new TaskException(hq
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

        private string ItemName() =>
            dataManager.GetExcelSheet<Item>().GetRowOrDefault(Task.ItemId!.Value)?.Name.ExtractText() ??
            Task.ItemId!.Value.ToString(CultureInfo.InvariantCulture);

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

        private unsafe void CheckCrystals(Recipe recipe, int crafts)
        {
            InventoryManager* inventoryManager = InventoryManager.Instance();
            var missing = MissingCrystals(
                Enumerable.Range(0, recipe.Ingredient.Count).Select(i => (recipe.Ingredient[i].RowId, (int)recipe.AmountIngredient[i])),
                crafts, id => inventoryManager->GetInventoryItemCount(id));
            if (missing.Count == 0)
                return;

            var items = dataManager.GetExcelSheet<Item>();
            string names = string.Join(", ", missing.Select(x => string.Create(CultureInfo.InvariantCulture, $"{x.Missing} {items.GetRowOrDefault(x.ItemId)?.Name.ExtractText()}")));
            string target = items.GetRowOrDefault(Task.ItemId!.Value)?.Name.ExtractText() ?? Task.ItemId.Value.ToString(CultureInfo.InvariantCulture);
            throw new NeedsPlayerException($"Crafting {target} needs {names} more. Bring them, for example from your retainers, then restart Questionable.");
        }

        private static int MaterialCrafts(Recipe recipe) =>
            MaterialCount(recipe) is > 0 and var crafts
                ? crafts
                : throw new TaskException("The quest's craft materials are gone; check your inventory before restarting");

        private static unsafe int MaterialCount(Recipe recipe)
        {
            int crafts = int.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                uint ingredient = recipe.Ingredient[i].RowId;
                byte amount = recipe.AmountIngredient[i];
                if (ingredient == 0 || amount == 0)
                    continue;
                InventoryManager* inventoryManager = InventoryManager.Instance();
                int owned = inventoryManager->GetInventoryItemCount(ingredient, isHq: false, checkEquipped: false) +
                            inventoryManager->GetInventoryItemCount(ingredient, isHq: true, checkEquipped: false);
                crafts = Math.Min(crafts, owned / amount);
            }

            return crafts == int.MaxValue ? 0 : crafts;
        }

        private static unsafe int CountInInventory(CraftingItem item)
        {
            InventoryManager* inventoryManager = InventoryManager.Instance();
            if (inventoryManager == null)
                throw new TaskException("Inventory is unavailable; cannot verify the craft objective");
            return CountMatchingItems(item.Quality,
                inventoryManager->GetInventoryItemCount(item.ItemId, isHq: false, checkEquipped: false),
                inventoryManager->GetInventoryItemCount(item.ItemId, isHq: true, checkEquipped: false),
                inventoryManager->GetInventoryItemCount(item.ItemId + 500000, isHq: false, checkEquipped: false));
        }

        // On a crafting class combat doesn't make sense, and we can't change classes in combat.
        public override bool ShouldInterruptOnDamage() => false;
    }
}
