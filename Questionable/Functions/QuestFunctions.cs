using ECommons.ExcelServices;
using static Questionable.Domain.QuestInfo;
using static Questionable.Utils.CacheUtils;
using GrandCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;
using Quest = Questionable.Domain.Quest;

namespace Questionable.Functions;

[RegisterSingleton]
internal sealed class QuestFunctions
(
    IQuestCatalog catalog,
    IQuestGameState state,
    AlliedSocietyData alliedSocietyData,
    Configuration configuration,
    AutoSnipe? autoSnipe = null)
{
    internal Dictionary<ushort, HashSet<IQuestInfo>> prereqCache = [];

    internal void PopulatePrereqCache(ushort topLevelId, IQuestInfo questInfo, int depth = 0)
    {
        if (depth >= 20) return;
        if (depth != 0 && questInfo.IsMainScenarioQuest) return;
        if (!prereqCache.ContainsKey(topLevelId))
            prereqCache[topLevelId] = [];

        foreach (PreviousQuestInfo q in questInfo.PreviousQuests)
        {
            if (!catalog.TryGetQuestInfo(q.QuestId, out IQuestInfo? qInfo)) continue;

            prereqCache[topLevelId].Add(qInfo);

            if (!prereqCache.ContainsKey(qInfo.QuestId.Value))
            {
                prereqCache[qInfo.QuestId.Value] = [];
                PopulatePrereqCache(qInfo.QuestId.Value, qInfo, 0);
            }

            if (qInfo is QuestInfo qstInfo)
                PopulatePrereqCache(topLevelId, qstInfo, depth + 1);
        }
    }

    private static readonly Dictionary<uint, ushort> OpeningQuests = new()
    {
        [181] = 107, // Limsa Lominsa
        [182] = 594, // Ul'dah
        [183] = 39, // Gridania
    };

    internal static bool IsOpeningZone(uint territoryId) => OpeningQuests.ContainsKey(territoryId);

    private ushort? _randomCompanyQuest;
    [SuppressMessage("Security", "CA5394")]
    public QuestReference GetCurrentQuest(bool allowNewMsq = true, bool skipPriority = false)
    {
        QuestReference internalQuest = GetCurrentQuestInternal(allowNewMsq, skipPriority);
        (ElementId? currentQuest, byte sequence, MainScenarioQuestState questState) = internalQuest;

        if (currentQuest == null || currentQuest.Value == 0)
        {
            // Once it's turned in, accepting it again would wait forever (39).
            if (OpeningQuests.TryGetValue(state.TerritoryType, out ushort opening) && !state.IsQuestComplete(opening))
                return new(new QuestId(opening), 0, MainScenarioQuestState.Available);

            return QuestReference.NoQuest(questState);
        }

        if (currentQuest.Value == 681)
        {
            if (IsQuestAccepted(currentQuest) || IsQuestComplete(currentQuest))
                return new(currentQuest, sequence, questState);

            if (configuration.General.GrandCompany.Equals(GrandCompany.None))
            {
                if (_randomCompanyQuest == null)
                {
                    Random rand = new();
                    _randomCompanyQuest = (ushort)(rand.Next() % 2 + 680);
                }
                return new(new QuestId(_randomCompanyQuest.Value), 0, questState);
            }
            return configuration.General.GrandCompany switch
            {
                GrandCompany.TwinAdder => new(new QuestId(680), 0, questState),
                GrandCompany.Maelstrom => new(new QuestId(681), 0, questState),
                GrandCompany.ImmortalFlames => new(new QuestId(682), 0, questState),
                var _ => QuestReference.NoQuest(MainScenarioQuestState.Unavailable)
            };
        }

        if (currentQuest.Value == 3856 && !state.IsMountUnlocked(1)) // We Come in Peace
        {
            ushort chocoboQuest = ChocoboQuest();
            if (chocoboQuest != 0 && !state.IsQuestComplete(chocoboQuest))
                return new(new QuestId(chocoboQuest), state.GetQuestSequence(chocoboQuest), questState);
        }

        return internalQuest;
    }

    // Set on start, not on pick: the carrying status comes a moment after the next pick (1344).
    internal ElementId? RunningQuest { get; set; }

    private ushort ChocoboQuest() => (GrandCompany)state.GrandCompany switch
    {
        GrandCompany.TwinAdder => 700,
        GrandCompany.Maelstrom => 701,
        GrandCompany.ImmortalFlames => 702,
        var _ => 0
    };

    // The Chocobo Issuance costs 200 seals.
    private QuestId? ChocoboFirst()
    {
        ushort quest = ChocoboQuest();
        return quest != 0 && !state.IsMountUnlocked(1) && state.CompanySeals >= 200 &&
               catalog.IsKnownQuest(new QuestId(quest)) && IsReadyToAcceptQuest(new QuestId(quest))
            ? new QuestId(quest)
            : null;
    }

    public QuestReference GetCurrentQuestInternal(bool allowNewMsq, bool skipPriority = false)
    {
        if (!state.HasQuestManager)
            return QuestReference.NoQuest(MainScenarioQuestState.Unavailable);

        // A turn-in would otherwise send the run off on side quests.
        (QuestReference msqQuest, string? _) = GetMainScenarioQuest();
        if (msqQuest.CurrentQuest != null && !catalog.IsKnownQuest(msqQuest.CurrentQuest) ||
            SetAsideQuests.Contains(msqQuest.CurrentQuest, msqQuest.Sequence))
            msqQuest = QuestReference.NoQuest(msqQuest.State);

        if (msqQuest.CurrentQuest != null && !IsQuestAccepted(msqQuest.CurrentQuest))
        {
            if (allowNewMsq && ChocoboFirst() is { } chocobo)
                return new(chocobo, state.GetQuestSequence(chocobo.Value), msqQuest.State);
            if (allowNewMsq)
                return !skipPriority && GetClassQuestFirst(msqQuest.CurrentQuest) is { } classQuest
                    ? new(classQuest, state.GetQuestSequence(classQuest.Value), msqQuest.State)
                    : msqQuest;

            msqQuest = QuestReference.NoQuest(msqQuest.State);
        }

        List<(ElementId Quest, byte Sequence)> trackedQuests = [];
        foreach (ushort trackedQuestId in state.TrackedQuestIds)
        {
            ElementId currentQuest = new QuestId(trackedQuestId);
            byte sequence = state.GetQuestSequence(trackedQuestId);
            if (catalog.IsKnownQuest(currentQuest) && !SetAsideQuests.Contains(currentQuest, sequence) && !IsQuestHidden(currentQuest) &&
                !StillCollecting(trackedQuestId, sequence))
                trackedQuests.Add((currentQuest, sequence));
        }

        if (allowNewMsq)
            trackedQuests.RemoveAll(x => StoryLockedAetheryte(x.Quest) != null);

        if (configuration.General.SkipLowPriorityDuties && trackedQuests.Count > 0)
        {
            IReadOnlyList<(uint CfcId, ElementId QuestId, int Sequence)> lowPriorityQuests = catalog.LowPriorityCfcQuests;
            trackedQuests.RemoveAll(x => lowPriorityQuests.Any(y => x.Quest == y.QuestId && x.Sequence == y.Sequence));
        }

        if (trackedQuests.Count > 0)
        {
            (ElementId firstTrackedQuest, byte firstTrackedSequence) = trackedQuests[0];
            EAlliedSociety firstTrackedAlliedSociety =
                CommonTurnIn(firstTrackedQuest);
            if (firstTrackedAlliedSociety != EAlliedSociety.None)
            {
                List<(ElementId Quest, byte Sequence)> sameSocietyQuests = [.. trackedQuests.Skip(1)
                    .Concat(state.NormalQuests.Where(x => !x.IsHidden)
                        .Select(x => (Quest: (ElementId)new QuestId(x.QuestId), x.Sequence)))
                    .Where(quest => quest.Quest != firstTrackedQuest && catalog.IsKnownQuest(quest.Quest) &&
                                    CommonTurnIn(quest.Quest) == firstTrackedAlliedSociety)
                    .DistinctBy(x => x.Quest)];
                if (sameSocietyQuests.Count > 0)
                {
                    List<(ElementId Quest, byte Sequence)> dailies = [(firstTrackedQuest, firstTrackedSequence), .. sameSocietyQuests];
                    int carried = state.IsCarrying ? dailies.FindIndex(x => x.Quest == RunningQuest) : -1;
                    if (carried >= 0)
                        return new(dailies[carried].Quest, dailies[carried].Sequence, msqQuest.State);

                    if (GetWaitingCraft(dailies) is { } craft)
                        return new(craft.Quest, craft.Sequence, msqQuest.State);

                    if (firstTrackedSequence == 255)
                    {
                        List<(ElementId Quest, byte Sequence)> unfinished = [.. sameSocietyQuests.Where(x =>
                            x.Sequence != 255 || (catalog.TryGetQuest(x.Quest, out Quest? quest) && !IsReadyToCompleteQuest(quest)))];
                        if (unfinished.Count > 0)
                        {
                            (ElementId questId, byte sequence) = PreferThisZone(unfinished);
                            return new(questId, sequence, msqQuest.State);
                        }
                    }
                    else if (!IsOnAlliedSocietyMount())
                    {
                        sameSocietyQuests.Insert(0, (firstTrackedQuest, firstTrackedSequence));

                        alliedSocietyData.GetCommonNpcs(firstTrackedAlliedSociety,
                            out uint[]? normalNpcs,
                            out uint[] _);

                        if (normalNpcs.Length > 0)
                        {
                            (ElementId, byte)? talkToNormalNpcs = sameSocietyQuests
                                .Where(x => x.Sequence < 255 && IsInteractSequence(x.Quest, x.Sequence, normalNpcs) &&
                                            StageZone(x.Quest, x.Sequence) == state.TerritoryType)
                                .Cast<(ElementId, byte)?>()
                                .FirstOrDefault();
                            if (talkToNormalNpcs != null)
                                return new(talkToNormalNpcs.Value.Item1, talkToNormalNpcs.Value.Item2, msqQuest.State);
                        }

                        (ElementId questId, byte sequence) = PreferThisZone([.. sameSocietyQuests.Where(x => x.Sequence < 255)]);
                        return new(questId, sequence, msqQuest.State);
                    }
                }
            }

            return new(firstTrackedQuest, firstTrackedSequence, msqQuest.State);
        }

        ElementId? priorityQuest = skipPriority ? null : ChocoboFirst() ?? NextPriorityQuests
            .Where(x => x.IsAvailable && !SetAsideQuests.Contains(x.QuestId, state.GetQuestSequence(x.QuestId.Value)))
            .Select(x => x.QuestId)
            .FirstOrDefault();
        if (priorityQuest != null)
        {
            return new(priorityQuest, state.GetQuestSequence(priorityQuest.Value), msqQuest.State);
        }

        if (msqQuest.CurrentQuest != null)
        {
            return msqQuest;
        }

        return QuestReference.NoQuest(msqQuest.State);
    }

    public (QuestReference, string?) GetMainScenarioQuestId() => ReadMainScenarioQuest(out _);

    private (QuestReference, string?) ReadMainScenarioQuest(out bool newGamePlus)
    {
        newGamePlus = false;
        if (configuration.Advanced.StopMSQ)
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), "Stop MSQ");
        if (state.IsQuestComplete(3759) && state.NewGamePlusQuestId is { } newGamePlusQuestId) // Memories Rekindled
        {
            newGamePlus = true;
            return (new(new QuestId(newGamePlusQuestId), state.GetQuestSequence(newGamePlusQuestId), MainScenarioQuestState.Available), "NG+");
        }

        ScenarioGuide guide = state.ReadScenarioGuide();
        if (guide.State == EScenarioGuideState.Missing)
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _L("The Main Scenario Guide isn't available"));

        if (guide.State == EScenarioGuideState.Loading)
            return (QuestReference.NoQuest(MainScenarioQuestState.LoadingScreen), _L("Loading the Main Scenario Guide"));

        QuestId currentQuest = OwnStartQuest(new(guide.QuestId));
        return (new(currentQuest, state.GetQuestSequence(currentQuest.Value), MainScenarioQuestState.Available), $"sq: {currentQuest}");
    }

    // The game's guide can name another starting class's quest first, which this character never gets (108 for an arcanist).
    private QuestId OwnStartQuest(QuestId questId)
    {
        Job firstClass = (Job)state.FirstClass;
        return firstClass != Job.ADV && catalog.TryGetQuestInfo(questId, out IQuestInfo? info) &&
               info is QuestInfo { ClassUnlock: not Job.ADV } &&
               catalog.MainScenarioQuests.FirstOrDefault(x => x.ClassUnlock == firstClass)?.QuestId is QuestId own
            ? own
            : questId;
    }

    public (IQuestInfo Quest, short PlayerLevel)? LevelLockedMainScenario()
    {
        (QuestReference source, string? _) = ReadMainScenarioQuest(out bool newGamePlus);
        if (newGamePlus || source.State != MainScenarioQuestState.Available ||
            source.CurrentQuest is not QuestId { Value: not 0 } questId ||
            !catalog.TryGetQuest(questId, out Quest? quest) || IsQuestAcceptedOrComplete(questId))
            return null;

        short playerLevel = state.StoryLevel;
        if (playerLevel == 0 || quest.Info.Level <= playerLevel || !IsReadyToAcceptQuest(questId, ignoreLevel: true))
            return null;

        return (quest.Info, playerLevel);
    }

    public (QuestReference, string?) GetMainScenarioQuest()
    {
        (QuestReference source, string? extraData) = ReadMainScenarioQuest(out bool newGamePlus);
        if (newGamePlus || source.State != MainScenarioQuestState.Available)
            return (source, extraData);

        QuestId currentQuest = (QuestId)source.CurrentQuest!;
        if (currentQuest.Value == 0)
        {
            if (IsMainScenarioComplete())
                return (QuestReference.NoQuest(MainScenarioQuestState.Complete), _L("Main Scenario is complete"));

            List<QuestInfo> potentialQuests = catalog.MainScenarioQuests
                    .Where(x => IsReadyToAcceptQuest(x.QuestId, ignoreLevel: true) &&
                                x.Expansion <= (EExpansionVersion)state.MaxExpansion)
                    .ToList();
            if (potentialQuests.Count == 0)
                return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _L("No potential quests found"));

            if (potentialQuests.Count > 1)
            {
                // The agent data can briefly not know the next quest.
                if (potentialQuests.All(x => x.QuestId.Value is 680 or 681 or 682))
                {
                    currentQuest = new(681); // The Company You Keep; GetCurrentQuest picks the right one
                }
                else if (potentialQuests.Any(x => x.QuestId.Value == 1583))
                    currentQuest = new(1583); // HW: Over the Wall vs. Onwards and Upwards
                else if (potentialQuests.Any(x => x.QuestId.Value == 2451))
                    currentQuest = new(2451); // SB: A Friend of a Friend in Need vs. A Familiar Face Forgotten
                else if (potentialQuests.Any(x => x.QuestId.Value == 3282))
                    currentQuest = new(3282); // ShB: In Search of Alphinaud vs. In Search of Alisaie
                else if (potentialQuests.Any(x => x.QuestId.Value == 4359))
                    currentQuest = new(4359); // EW: Hitting the Books vs. For Thavnair Bound
                else if (potentialQuests.Any(x => x.QuestId.Value == 4865))
                    currentQuest = new(4865); // DT: To Kozama'uk vs. To Urqopacha

                if (currentQuest.Value == 0)
                {
                    return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _L("Multiple potential quests found:") + " " +
                                                                                        string.Join(", ", potentialQuests.Select(x => x.QuestId.Value)));
                }
            }
            else
                currentQuest = (QuestId)potentialQuests.Single().QuestId;
        }

        if (IsQuestAccepted(currentQuest) && state.GetQuestProgress(currentQuest.Value)!.IsHidden)
            return (QuestReference.NoQuest(MainScenarioQuestState.Available), ("Quest accepted but hidden"));

        // This can be a quest just completed; 255 is its end sequence.
        if (IsQuestComplete(currentQuest))
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _LF("Quest {0} complete", currentQuest.Value));

        if (!IsReadyToAcceptQuest(currentQuest, ignoreLevel: true))
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _LF("Not ready to accept quest {0}", currentQuest.Value));

        short currentLevel = state.StoryLevel;
        if (currentLevel != 0 && catalog.TryGetQuest(currentQuest, out Quest? levelQuest) &&
            levelQuest.Info.Level > currentLevel)
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _L("Low level"));

        if (!state.HasPlayer)
            return (QuestReference.NoQuest(MainScenarioQuestState.LoadingScreen), _L("In loading screen"));

        if (catalog.TryGetQuest(currentQuest, out Quest? quest)
            && quest.Info.Level > currentLevel)
        {
            return (QuestReference.NoQuest(MainScenarioQuestState.Unavailable), _L("Low level"));
        }

        return (new(currentQuest, state.GetQuestSequence(currentQuest.Value), MainScenarioQuestState.Available), extraData);
    }

    private bool IsOnAlliedSocietyMount()
    {
        ushort mountId = state.CurrentMountId;
        return mountId != 0 && alliedSocietyData.Mounts.ContainsKey(mountId);
    }

    public bool KeepDaily(Quest quest, byte sequence)
    {
        if (!IsQuestAccepted(quest.Id))
            return false;
        // The game refuses another daily's items while carrying something (1275).
        if (!quest.Root.Interruptible || sequence > 0 && state.IsCarrying)
            return true;
        if (!alliedSocietyData.Mounts.TryGetValue(state.CurrentMountId, out AlliedSocietyMount? mount))
            return false;

        return quest.AllSteps().Any(x => x.Sequence.Sequence > 0 && x.Sequence.Sequence < sequence &&
                   x.Step.DataId is { } dataId && mount.IssuerDataIds.Contains(dataId)) &&
               // Holding on here hands dailies in one at a time.
               Controller.Steps.QuestCleanUp.UsesSocietyMount(quest, sequence);
    }

    public bool CanQueueSociety(ElementId questId) =>
        catalog.TryGetQuestInfo(questId, out IQuestInfo? info) &&
        (info.AlliedSociety == EAlliedSociety.None ||
         catalog.TryGetQuest(questId, out Quest? quest) && CanQueueSociety(quest) && !NeedsPlayer(quest));

    public bool NeedsPlayer(Quest quest) => NeedsPlayer(quest, autoSnipe?.IsReady == true);

    // A daily that waits for the player would use up the allowance.
    internal static bool NeedsPlayer(Quest quest, bool autoSnipe) =>
        quest.Info.IsRepeatable && quest.AllSteps().Any(x =>
            x.Step.InteractionType is EInteractionType.Instruction or EInteractionType.WaitForManualProgress ||
            x.Step.InteractionType == EInteractionType.Snipe && !autoSnipe);

    internal static bool CanQueueSociety(Quest quest) =>
        quest.Info.AlliedSociety == EAlliedSociety.None || !quest.Root.Disabled;

    public string? GetDailyBlock(QuestId questId)
    {
        if (!IsDailyAlliedSocietyQuest(questId) || IsQuestAccepted(questId) || IsPriorityQuestDone(questId) ||
            SocietyAllowances == 0 || !IsSocietyDailyAvailable(questId) ||
            IsReadyToAcceptQuest(questId, ignoreLevel: true))
            return null;

        var (_, reasons) = IsQuestLocked(questId);
        return reasons is { Length: > 0 }
            ? string.Join(", ", reasons)
            : _L("Quest is unavailable for this character.");
    }

    private (ElementId Quest, byte Sequence)? GetWaitingCraft(List<(ElementId Quest, byte Sequence)> quests)
    {
        foreach ((ElementId questId, byte sequence) in quests)
        {
            if (sequence == 255 && catalog.TryGetQuest(questId, out Quest? quest) &&
                quest.FindSequence(255)?.Steps.FirstOrDefault(x => x.InteractionType == EInteractionType.Craft) is { ItemId: { } itemId } &&
                HasCraftMaterials(itemId))
                return (questId, sequence);
        }

        return null;
    }

    public bool HasCraftMaterials(uint itemId) => state.HasCraftMaterials(itemId);

    private (ElementId Quest, byte Sequence) PreferThisZone(List<(ElementId Quest, byte Sequence)> quests)
    {
        List<((ElementId Quest, byte Sequence) Entry, uint? Zone)> zones =
            [.. quests.Select(x => (x, StageZone(x.Quest, x.Sequence)))];
        foreach (((ElementId Quest, byte Sequence) entry, uint? zone) in zones)
        {
            if (zone == state.TerritoryType)
                return entry;
        }

        return zones.GroupBy(x => x.Zone).OrderByDescending(x => x.Count()).First().First().Entry;
    }

    private uint? StageZone(ElementId questId, byte sequence)
    {
        if (!catalog.TryGetQuest(questId, out Quest? quest) || quest.FindSequence(sequence) is not { } stage)
            return null;
        return (stage.Steps.FirstOrDefault(x => x.Position != null) ?? stage.Steps.FirstOrDefault())?.TerritoryId;
    }

    private bool IsReadyToCompleteQuest(Quest quest) => state.IsReadyToTurnIn(quest.Id.Value);

    // Only the hand-in is left, and the player gathers its items by hand (4040: 15 timeworn artifacts).
    internal bool StillCollecting(ushort questId, byte sequence) =>
        sequence == 255 && catalog.TryGetQuest(new QuestId(questId), out Quest? quest) &&
        quest.FindSequence(255)?.Steps is { Count: > 0 } steps &&
        steps.All(x => x.InteractionType == EInteractionType.CompleteQuest) &&
        state.CollectGoals(questId).Any(x => x.Count >= 2 && state.ItemCount(x.ItemId) < x.Count &&
            // Items the path gets itself can be handed in before the last stage (1114).
            !quest.AllSteps().Any(y => y.Step.ItemId == x.ItemId || y.Step.ItemsToGather.Any(z => z.ItemId == x.ItemId)));

    // Coming back starts the stage over, which only gathering and fishing survive.
    public bool CanHandInLater(Quest quest, byte sequence, int step) =>
        sequence == 255 && quest.FindSequence(255)?.Steps is { } steps && step == steps.Count - 1 &&
        steps.Take(step).All(x => x.InteractionType is EInteractionType.Gather or EInteractionType.Fish) &&
        IsReadyToCompleteQuest(quest);

    public bool OnlyTurnInLeft(Quest quest, byte sequence) =>
        quest.Root.Disabled && sequence == 255 && IsQuestAccepted(quest.Id) && IsReadyToCompleteQuest(quest);

    private CachedValue<List<ElementId>> _openQuests = new(ttlSeconds: 2);

    public List<ElementId> OpenQuests => _openQuests.Get(GetOpenQuests);

    private EAlliedSociety CommonTurnIn(ElementId id) =>
        alliedSocietyData.GetCommonTurnIn(catalog.TryGetQuestInfo(id, out IQuestInfo? info) ? info : null);

    private List<ElementId> GetOpenQuests()
    {
        List<(ElementId QuestId, byte Sequence)> openQuests = [];
        foreach ((ushort normalQuestId, byte sequence, bool isHidden) in state.NormalQuests)
        {
            if (isHidden)
                continue;

            QuestId questId = new(normalQuestId);

            if (CommonTurnIn(questId) != EAlliedSociety.None)
                continue;

            if (catalog.TryGetQuest(questId, out Quest? quest) &&
                quest.FindSequence(sequence) != null)
                openQuests.Add((questId, sequence));
        }

        return
        [
            .. openQuests
                .OrderByDescending(x => x.Sequence == 255)
                .Select(x => x.QuestId)
        ];
    }

    private bool IsInteractSequence(ElementId questId, byte sequenceNo, uint[] dataIds)
    {
        if (catalog.TryGetQuest(questId, out Quest? quest))
        {
            QuestSequence? sequence = quest.FindSequence(sequenceNo);
            return sequence != null &&
                   sequence.Steps.All(x =>
                       x is { InteractionType: EInteractionType.WalkTo } ||
                       (x is { InteractionType: EInteractionType.Interact, DataId: { } dataId } &&
                        dataIds.Contains(dataId)));
        }

        return false;
    }

    public QuestProgressInfo? GetQuestProgressInfo(ElementId elementId) => state.GetQuestProgressInfo(elementId);

    private CachedValue<List<PriorityQuestInfo>> _nextPriorityQuests = new(ttlSeconds: 2);
    public List<PriorityQuestInfo> NextPriorityQuests => _nextPriorityQuests.Get(GetNextPriorityQuests);

    private CachedValue<List<ElementId>> _startedPriorityQuests = new(ttlSeconds: 2);
    public List<ElementId> StartedPriorityQuests => _startedPriorityQuests.Get(() =>
        [.. GetPriorityQuests().Where(x => IsQuestAccepted(x) && !IsSetAside(x))]);

    private List<PriorityQuestInfo> GetNextPriorityQuests()
    {
        int gil = state.Gil;

        return GetPriorityQuests()
            .Where(x => IsReadyToAcceptQuest(x))
            .Select(x =>
            {
                if (!catalog.TryGetQuest(x, out Quest? quest))
                    return new(x, _L("Unknown quest"));

                QuestStep? firstStep = quest.FindSequence(0)?.FindStep(0);
                if (firstStep == null)
                    return new(x, _L("The quest path has no first step"));

                if (!state.IsTeleportUnlocked)
                {
                    if (!CanBeDoneWithoutTeleport(quest))
                        return new(x, _L("Teleport not unlocked"));
                }
                else
                {
                    int teleportCosts = GetTeleportCost(quest);
                    if (gil < teleportCosts)
                    {
                        return new(x,
                            _LF("Not enough gil, estimated cost: {0:N0}{1}", teleportCosts, SeIconChar.Gil.ToIconString()));
                    }
                }

                EAetheryteLocation? firstLockedAetheryte = GetFirstLockedAetheryte(quest, strict: true);
                if (firstLockedAetheryte != null)
                    return new(x, _LF("Aetheryte locked: {0}", AetheryteData.NameOf(firstLockedAetheryte.Value)));

                return new PriorityQuestInfo(x);
            })
            .ToList();
    }

    private (ElementId Msq, ElementId Quest)? _classQuestFirst;

    private ElementId? GetClassQuestFirst(ElementId msq)
    {
        if (_classQuestFirst is { } kept && kept.Msq == msq &&
            (CanContinue(kept.Quest) || NextPriorityQuests.Any(x => x.QuestId == kept.Quest && x.IsAvailable && !IsSetAside(x.QuestId))))
            return kept.Quest;
        _classQuestFirst = null;

        QuestStep? msqStart = catalog.TryGetQuest(msq, out Quest? msqData) ? msqData.FindSequence(0)?.FindStep(0) : null;
        if (!CanReturnTo(msqStart?.TerritoryId))
            return null;

        List<ElementId> classQuests = GetPriorityQuests(onlyClassAndRoleQuests: true);
        ElementId? pick = classQuests.FirstOrDefault(CanContinue) ?? NextPriorityQuests
            .Where(x => x.IsAvailable && classQuests.Contains(x.QuestId) && !IsSetAside(x.QuestId))
            .Select(x => x.QuestId)
            .FirstOrDefault();
        if (pick != null)
        {
            _classQuestFirst = (msq, pick);
            Svc.Log.Information($"Doing class quest {pick} before story quest {msq}");
        }

        return pick;
    }

    // A role quest in a locked zone would hold up the story (3245).
    internal bool CanContinue(ElementId questId) =>
        IsQuestAccepted(questId) && !IsQuestHidden(questId) && !IsSetAside(questId) &&
        !(catalog.TryGetQuest(questId, out Quest? quest) && GetFirstLockedAetheryte(quest, strict: true) != null);

    // An accepted class quest in a zone the story hasn't opened yet would hold up the story.
    internal EAetheryteLocation? StoryLockedAetheryte(ElementId questId) =>
        IsQuestAccepted(questId) && IsClassOrRoleQuest(questId) && catalog.TryGetQuest(questId, out Quest? quest) &&
        GetFirstLockedAetheryte(quest, strict: true) is { } aetheryte && CanDoStory()
            ? aetheryte
            : null;

    private bool IsClassOrRoleQuest(ElementId questId) =>
        catalog.TryGetQuestInfo(questId, out IQuestInfo? info) &&
        info is QuestInfo { NewGamePlusChapter: not 0, IsMainScenarioQuest: false } questInfo &&
        (QuestData.JobToClassQuestChapterIds.Values.Any(x => x.Contains(questInfo.NewGamePlusChapter)) ||
         QuestData.AllRoleQuestChapters.Any(x => x.Contains(questInfo.NewGamePlusChapter)));

    private bool CanDoStory()
    {
        (QuestReference guide, string? _) = ReadMainScenarioQuest(out bool _);
        if (guide.CurrentQuest is QuestId { Value: not 0 } current && IsQuestAcceptedOrComplete(current))
        {
            // The guide shows a finished quest for a moment before it moves on.
            return !IsQuestAccepted(current) ||
                   (state.TrackedQuestIds.Contains(current.Value) && catalog.IsKnownQuest(current) &&
                    !IsQuestHidden(current) && !IsSetAside(current));
        }

        (QuestReference story, string? _) = GetMainScenarioQuest();
        return story.State == MainScenarioQuestState.LoadingScreen ||
               (story.CurrentQuest is { } next && catalog.IsKnownQuest(next) && !IsSetAside(next));
    }

    public byte GetQuestSequence(ElementId questId) => state.GetQuestSequence(questId.Value);

    // Later zones only open through the story, so leaving one without a teleport back can strand the run.
    internal bool CanReturnTo(uint? territory) => HasTeleport(state.TerritoryType) || HasTeleport(territory);

    private bool HasTeleport(uint? territory) =>
        territory is { } zone && QuestSelectionController.CityZones(zone).SelectMany(state.AetherytesIn).Any(state.IsAetheryteUnlocked);

    private bool IsSetAside(ElementId questId) => SetAsideQuests.Contains(questId, GetQuestSequence(questId));

    private IEnumerable<(uint From, uint To)> ZoneChanges(Quest quest)
    {
        uint current = state.TerritoryType;
        byte reached = IsQuestAccepted(quest.Id) ? GetQuestSequence(quest.Id) : (byte)0;
        foreach ((QuestSequence sequence, int _, QuestStep step) in quest.AllSteps())
        {
            if (sequence.Sequence < reached)
                continue;
            // Territory 1 marks steps that never travel.
            if (step.TerritoryId is 0 or 1)
                continue;
            if (step.TerritoryId != current)
                yield return (current, step.TerritoryId);
            current = step.TargetTerritoryId ?? step.TerritoryId;
        }
    }

    private bool IsWalk((uint From, uint To) change) => state.RegionOf(change.From) == state.RegionOf(change.To);

    // Later regions are opened zone by zone by the story.
    private static readonly uint[] OpenRegions = [22, 23, 24];

    private bool IsOpenWalk((uint From, uint To) change) => IsWalk(change) && OpenRegions.Contains(state.RegionOf(change.To));

    internal bool CanBeDoneWithoutTeleport(Quest quest) =>
        quest.FindSequence(0)?.FindStep(0)?.TerritoryId == state.TerritoryType && ZoneChanges(quest).All(IsWalk);

    internal EAetheryteLocation? GetFirstLockedAetheryte(Quest quest, bool strict = false)
    {
        HashSet<EAetheryteLocation> attunedByQuest =
        [
            .. quest.AllSteps()
                .Select(x => x.Step)
                .Where(x => x is { InteractionType: EInteractionType.AttuneAetheryte, Aetheryte: not null })
                .Select(x => x.Aetheryte!.Value)
        ];

        foreach ((uint From, uint To) change in ZoneChanges(quest)
                     .Where(x => !QuestSelectionController.IsSameCity(x.From, x.To) && (strict ? !IsOpenWalk(x) : !IsWalk(x))))
        {
            // Half of each city has no aetheryte of its own.
            List<EAetheryteLocation> aetherytes = [.. QuestSelectionController.CityZones(change.To).SelectMany(state.AetherytesIn)];
            if (aetherytes.Count > 0 && aetherytes.All(x => !state.IsAetheryteUnlocked(x) && !attunedByQuest.Contains(x)))
                return aetherytes[0];
        }

        return null;
    }

    internal int GetTeleportCost(Quest quest)
    {
        if (state.TeleportCosts is not { } teleportCosts)
            return 0;

        List<(EAetheryteLocation Aetheryte, uint Cost)> teleports =
        [
            .. ZoneChanges(quest)
                .Where(x => !QuestSelectionController.IsSameCity(x.From, x.To))
                .Select(x => state.AetherytesIn(x.To)
                    .Where(a => teleportCosts.ContainsKey((uint)a))
                    .Select(a => (a, teleportCosts[(uint)a]))
                    .OrderBy(a => a.Item2)
                    .FirstOrDefault())
                .Where(x => x.Item2 > 0)
        ];
        if (teleports.Count == 0)
            return 0;

        return teleports.Sum(x => (int)x.Cost);
    }

    public List<ElementId> GetPriorityQuests(bool onlyClassAndRoleQuests = false)
    {
        List<ElementId> priorityQuests = [];
        if (!onlyClassAndRoleQuests)
        {
            if (!configuration.Advanced.SkipARealmRebornHardModePrimals)
            {
                priorityQuests.AddRange(QuestData.HardModePrimals.Skip(1));
            }

            if (!configuration.Advanced.SkipCrystalTowerRaids)
                priorityQuests.AddRange(QuestData.CrystalTowerQuests);

            if (!configuration.Advanced.SkipFeistyLittleChocobo)
                priorityQuests.Add(new QuestId(1162));
        }

        if (!configuration.Advanced.SkipClassJobQuests)
        {
            Job classJob = (Job)state.CurrentClassJobId;
            uint[] shadowbringersChapters = QuestData.AllRoleQuestChapters.Select(x => x[0]).ToArray();
            if (classJob != Job.ADV)
            {
                priorityQuests.AddRange(catalog.GetKnownClassJobQuests(classJob)
                    .Where(x =>
                    {
                        if (!catalog.TryGetQuest(x.QuestId, out Quest? quest) ||
                            quest.Info is not QuestInfo questInfo)
                        {
                            return false;
                        }

                        if (shadowbringersChapters.Contains(questInfo.NewGamePlusChapter))
                            return !QuestData.FinalShadowbringersRoleQuests.Any(IsQuestComplete);

                        if (QuestData.AllRoleQuestChapters.Any(y => y.Contains(questInfo.NewGamePlusChapter)))
                            return false;

                        return true;
                    })
                    .Select(x => x.QuestId));
            }
        }

        return priorityQuests
            .Where(catalog.IsKnownQuest)
            .ToList();
    }

    public bool IsReadyToAcceptQuest(ElementId questId, bool ignoreLevel = false, bool redo = false)
    {
        // There is no way out of the opening instance (311).
        if (OpeningQuests.TryGetValue(state.TerritoryType, out ushort opening) && questId.Value != opening &&
            !state.IsQuestComplete(opening))
            return false;

        catalog.TryGetQuest(questId, out Quest? quest);
        IQuestInfo? info = quest?.Info;
        if (info == null)
            catalog.TryGetQuestInfo(questId, out info);
        if (info is { IsRepeatable: true })
        {
            if (IsQuestAccepted(questId))
                return false;

            if (questId is QuestId qId && IsDailyAlliedSocietyQuest(qId))
            {
                if (state.IsDailyQuestCompleted(questId.Value) || state.SocietyAllowances == 0)
                    return false;

                if (!IsSocietyDailyAvailable(qId))
                    return false;
            }
            else
            {
                if (IsQuestComplete(questId) && !redo)
                    return false;
            }
        }
        else
        {
            if (IsQuestAcceptedOrComplete(questId))
                return false;
        }

        if (!ignoreLevel)
        {
            short currentLevel = info is { IsMainScenarioQuest: true } ? state.StoryLevel : state.CurrentLevel;
            if (currentLevel != 0 && quest != null && quest.Info.Level > currentLevel)
                return false;
        }

        if (IsQuestUnobtainable(questId))
            return false;

        if (IsQuestLocked(questId) is (bool isLocked, var _))
            return !isLocked;

        return true;
    }

    // The game keeps a repeatable quest marked complete; it is only redone from the priority list.
    public bool CanRedoQuest(ElementId elementId) =>
        catalog.TryGetQuest(elementId, out Quest? quest) && quest.Info is QuestInfo { RepeatsAnytime: true } &&
        IsQuestComplete(elementId) && IsReadyToAcceptQuest(elementId, ignoreLevel: true, redo: true);

    public bool IsQuestAcceptedOrComplete(ElementId elementId) => IsQuestComplete(elementId) || IsQuestAccepted(elementId);

    public bool IsQuestAccepted(ElementId elementId)
    {
        if (elementId is QuestId questId)
            return IsQuestAccepted(questId);
        if (elementId is AlliedSocietyDailyId)
            return false;
        if (elementId is UnlockLinkId or AetherCurrentId)
            return false;

        throw new ArgumentOutOfRangeException(nameof(elementId));
    }

    public bool IsQuestAccepted(QuestId questId) => state.IsQuestAccepted(questId.Value);

    public bool IsQuestHidden(ElementId elementId) =>
        elementId is QuestId questId && state.GetQuestProgress(questId.Value)?.IsHidden == true;

    public bool IsQuestComplete(ElementId elementId)
    {
        if (elementId is QuestId questId)
            return IsQuestComplete(questId);
        if (elementId is AlliedSocietyDailyId)
            return false;
        if (elementId is UnlockLinkId unlockLinkId)
            return IsUnlockLinkUnlocked(unlockLinkId);
        if (elementId is AetherCurrentId zoneId)
            return GetMissingAetherCurrents(zoneId).Count == 0;

        throw new ArgumentOutOfRangeException(nameof(elementId));
    }

    public IReadOnlyList<uint> GetMissingAetherCurrents(AetherCurrentId zoneId) =>
        [.. ((AetherCurrentZoneInfo)catalog.GetQuestInfo(zoneId)).CurrentIds.Where(x => !state.IsAetherCurrentUnlocked(x))];

    public bool IsQuestComplete(QuestId questId) => state.IsQuestComplete(questId.Value);

    public bool IsUnlockLinkUnlocked(UnlockLinkId unlockLinkId) => state.IsUnlockLinkUnlocked(unlockLinkId.Value);

    public bool IsPriorityQuestDone(ElementId elementId)
    {
        if (elementId is QuestId questId && IsDailyAlliedSocietyQuest(questId))
        {
            if (IsQuestAccepted(questId))
                return false;
            return state.IsDailyQuestCompleted(questId.Value);
        }

        return IsQuestComplete(elementId);
    }

    public (bool isLocked, string[]? reasons) IsQuestLocked(ElementId elementId, ElementId? extraCompletedQuest = null)
    {
        if (elementId is QuestId questId)
            return IsQuestLocked(questId, extraCompletedQuest);
        if (elementId is AlliedSocietyDailyId alliedSocietyDailyId)
            return (IsQuestLocked(alliedSocietyDailyId), null);
        if (elementId is UnlockLinkId unlockLinkId)
            return (IsQuestLocked(unlockLinkId), null);
        if (elementId is AetherCurrentId zoneId)
            return (!ArePreviousQuestsMet(catalog.GetQuestInfo(zoneId), extraCompletedQuest), null);

        throw new ArgumentOutOfRangeException(nameof(elementId));
    }

    private (bool isLocked, string[]? reasons) IsQuestLocked(QuestId questId, ElementId? extraCompletedQuest = null)
    {
        List<string> lockedReason = [];

        QuestInfo questInfo = (QuestInfo)catalog.GetQuestInfo(questId);
        if (questInfo.GrandCompany != GrandCompany.None)
        {
            if (questInfo.GrandCompany != GetGrandCompany())
                lockedReason.Add(_L("Grand Company"));
            if (questInfo.GrandCompanyRank > GetGrandCompanyRank())
                lockedReason.Add(_L("Grand Company rank"));
        }

        bool isClassQuest = questInfo.NewGamePlusChapter != 0 &&
            QuestData.JobToClassQuestChapterIds.Values
                .Any(x => x.Contains(questInfo.NewGamePlusChapter));
        if (isClassQuest && questInfo.ClassJobs.Count >= 1 && questInfo.ClassJobs.Count <= 2)
        {
            var levels = state.ClassJobLevels;
            var index = questInfo.ClassJobs[0].GetData().ExpArrayIndex;
            if (index >= 0 && levels.Count > index && levels[index] < questInfo.Level)
                lockedReason.Add($"{_L("Low level")} ({questInfo.ClassJobs[0]})");
        }
        if (isClassQuest && questInfo.ClassJobs.Count > 5)
        {
            var levels = state.ClassJobLevels;
            var highest = levels.ToList().IndexOf(levels.Max());
            var highestJob = questInfo.ClassJobs.Where(x => x.GetData().ExpArrayIndex == highest).FirstOrNull();
            if (highestJob != null && levels[highest] < questInfo.Level)
                lockedReason.Add($"{_L("Low level")} ({ClassJobUtils.ClassToJobStone(highestJob.Value).Item1})");
        }

        if (questInfo.AlliedSociety != EAlliedSociety.None)
        {
            if (questInfo.IsRepeatable)
            {
                if (!IsSocietyDailyAvailable(questId))
                    lockedReason.Add(_L("Daily unavailable"));
            }
            else if (!IsSocietyStoryAvailable(questId))
            {
                lockedReason.Add(_L("Society reputation"));
            }
        }

        if (QuestData.DeliveryMoogleQuests.Contains(questInfo.QuestId))
        {
            byte currentDeliveryLevel = state.DeliveryLevel;
            if (extraCompletedQuest != null &&
                catalog.TryGetQuestInfo(extraCompletedQuest, out IQuestInfo? extraQuestInfo) &&
                extraQuestInfo is QuestInfo { IsMoogleDeliveryQuest: true })
                currentDeliveryLevel++;

            if (questInfo.MoogleDeliveryLevel > currentDeliveryLevel)
                lockedReason.Add(_L("Carrier level"));
        }

        // "An Ill-conceived Venture" needs retainers unlocked.
        if ((new ushort[] { 1432, 1433, 1434 }).Contains(questId.Value))
        {
            if (!state.HasRetainers)
                lockedReason.Add(_L("Retainers"));
        }

        if (!ArePreviousQuestsMet(questInfo, extraCompletedQuest))
            lockedReason.Add(PreviousQuestReason.Format(questInfo.PreviousQuestJoin == EQuestJoin.AtLeastOne,
                questInfo.PreviousQuests
                    .Where(x => !IsPreviousQuestMet(x) && !x.QuestId.Equals(extraCompletedQuest))
                    .Select(x => catalog.TryGetQuestInfo(x.QuestId, out IQuestInfo? info) ? info.Name : x.QuestId.ToString())
                    .ToList()));
        if (!ArePreviousInstancesMet(questInfo))
            lockedReason.Add(_L("Previous duty"));

        // The story moves the player into new zones itself (4860).
        if (!questInfo.IsMainScenarioQuest && catalog.TryGetQuest(questId, out Quest? quest) &&
            GetFirstLockedAetheryte(quest) is EAetheryteLocation firstLockedAetheryte)
            lockedReason.Add(_LF("Aetheryte locked: {0}", AetheryteData.NameOf(firstLockedAetheryte)));

        if (QuestData.SpecialPrerequisites.TryGetValue(questId.Value, out QuestPrerequisite? prerequisite) &&
            prerequisite.GetUnmetReason(state) is { } unmetReason)
            lockedReason.Add(unmetReason);
        lockedReason.AddRange(questInfo.Prerequisites.Select(x => x.GetUnmetReason(state)).OfType<string>());

        if (questInfo.IsSeasonalEvent && !questInfo.IsRunning(state.ActiveFestivals))
            lockedReason.Add(_L("Limited time event"));

        return (lockedReason.Count > 0, lockedReason.ToArray());
    }

    private bool IsQuestLocked(AlliedSocietyDailyId alliedSocietyDailyId)
    {
        byte currentRank = state.GetAlliedSocietyRank(alliedSocietyDailyId.AlliedSociety);
        return currentRank == 0 || currentRank < alliedSocietyDailyId.Rank;
    }

    private bool IsQuestLocked(UnlockLinkId unlockLinkId) => IsQuestUnobtainable(unlockLinkId);

    public bool IsDailyAlliedSocietyQuest(QuestId questId)
    {
        QuestInfo questInfo = (QuestInfo)catalog.GetQuestInfo(questId);
        return questInfo.AlliedSociety != EAlliedSociety.None && questInfo.IsRepeatable;
    }

    public uint SocietyAllowances => state.SocietyAllowances;

    public IReadOnlyList<(ushort Id, ushort Phase)> ActiveFestivals => state.ActiveFestivals;

    public bool IsOutOfSocietyAllowances(ElementId questId) =>
        questId is QuestId qId && IsDailyAlliedSocietyQuest(qId) && state.SocietyAllowances == 0;

    public bool IsSocietyDailyAvailable(QuestId questId)
    {
        if (!IsDailyAlliedSocietyQuest(questId))
            return false;

        QuestInfo questInfo = (QuestInfo)catalog.GetQuestInfo(questId);
        return state.GetAvailableSocietyQuests(questInfo.AlliedSociety).Contains(questId);
    }

    public bool IsSocietyStoryAvailable(QuestId questId)
    {
        QuestInfo questInfo = (QuestInfo)catalog.GetQuestInfo(questId);
        (EAlliedSocietyRank currentRank, ushort currentRep, ushort neededRep) = GetRankAndReputation(questInfo.AlliedSociety);
        return currentRank > questInfo.AlliedSocietyRank ||
               currentRank == questInfo.AlliedSocietyRank && (!questInfo.NeedsFullReputation || currentRep >= neededRep);
    }

    public (EAlliedSocietyRank, ushort, ushort) GetRankAndReputation(EAlliedSociety alliedSociety) =>
        ((EAlliedSocietyRank)state.GetAlliedSocietyRank((byte)alliedSociety),
        state.GetReputation((byte)alliedSociety),
        state.GetNeededReputation((byte)alliedSociety));

    public bool IsQuestUnobtainable(ElementId elementId, ElementId? extraCompletedQuest = null)
    {
        if (elementId is QuestId questId)
            return IsQuestUnobtainable(questId, extraCompletedQuest);
        if (elementId is UnlockLinkId unlockLinkId)
            return IsQuestUnobtainable(unlockLinkId);

        return false;
    }

    public bool IsQuestUnobtainable(QuestId questId, ElementId? extraCompletedQuest = null)
    {
        if (!catalog.TryGetQuestInfo(questId, out IQuestInfo? info))
            return true;

        QuestInfo questInfo = (QuestInfo)info;
        if (questInfo.Expansion > (EExpansionVersion)state.MaxExpansion)
            return true;

        // unobtainable on free trial
        if (state.MaxLevel == 80 &&
            (EExpansionVersion)state.MaxExpansion == EExpansionVersion.Shadowbringers &&
            (new ushort[]
            {
                1432, 1433, 1434
            }).Contains(questId.Value))
            return true;

        if (questInfo.QuestLocks.Count > 0)
        {
            int startedQuests = questInfo.QuestLocks.Count(x => IsQuestAcceptedOrComplete(x) || x.Equals(extraCompletedQuest));
            if (questInfo.QuestLockJoin == EQuestJoin.All && questInfo.QuestLocks.Count == startedQuests)
                return true;

            if (questInfo.QuestLockJoin == EQuestJoin.AtLeastOne && startedQuests > 0)
                return true;
        }

        if (catalog.GetLockedClassQuests((Job)state.FirstClass).Contains(questId))
            return true;

        if (IsQuestRemoved(questId))
            return true;

        return false;
    }

    private bool IsQuestUnobtainable(UnlockLinkId unlockLinkId)
    {
        if (unlockLinkId.Value == 506)
            return !state.IsFestivalActive(160, 2);
        if (unlockLinkId.Value == 568)
            return !state.IsFestivalActive(160, 3);

        return true;
    }

    public static bool IsQuestRemoved(ElementId elementId)
    {
        if (elementId is QuestId questId)
            return IsQuestRemoved(questId);

        return false;
    }

    private static bool IsQuestRemoved(QuestId questId) => questId.Value is 487 or 1428 or 1429;

    public bool ArePreviousQuestsMet(ElementId questId, ElementId currentQuest) =>
        !catalog.TryGetQuestInfo(questId, out IQuestInfo? info) || ArePreviousQuestsMet(info, currentQuest);

    private bool ArePreviousQuestsMet(IQuestInfo questInfo, ElementId? extraCompletedQuest)
    {
        if (questInfo.PreviousQuests.Count == 0)
            return true;

        int count = questInfo.PreviousQuests.Count(x =>
            IsPreviousQuestMet(x) || x.QuestId.Equals(extraCompletedQuest));
        if (questInfo.PreviousQuestJoin == EQuestJoin.All &&
            questInfo.PreviousQuests.Count == count)
            return true;
        if (questInfo.PreviousQuestJoin == EQuestJoin.AtLeastOne && count > 0)
            return true;

        return false;
    }

    internal bool IsPreviousQuestMet(PreviousQuestInfo previousQuestInfo)
    {
        if (IsQuestComplete(previousQuestInfo.QuestId))
            return true;

        if (previousQuestInfo.Sequence != 0 && IsQuestAccepted(previousQuestInfo.QuestId))
        {
            QuestProgressInfo? progress = GetQuestProgressInfo(previousQuestInfo.QuestId);
            return progress != null && progress.Sequence >= previousQuestInfo.Sequence;
        }

        return false;
    }

    private bool ArePreviousInstancesMet(QuestInfo questInfo)
    {
        if (questInfo.PreviousInstanceContent.Count == 0)
        {
            return true;
        }

        int completedInstances = questInfo.PreviousInstanceContent.Count(state.IsInstanceContentCompleted);

        if (questInfo.PreviousInstanceContentJoin == EQuestJoin.All &&
            questInfo.PreviousInstanceContent.Count == completedInstances)
            return true;
        if (questInfo.PreviousInstanceContentJoin == EQuestJoin.AtLeastOne && completedInstances > 0)
            return true;

        return false;
    }

    public bool HasClassJobAtQuestLevel(ElementId questId)
    {
        if (!catalog.TryGetQuestInfo(questId, out IQuestInfo? questInfo))
            return false;

        if (questInfo.ClassJobs.Count == 0)
            return state.CurrentLevel >= questInfo.Level;

        return questInfo.ClassJobs.Any(job => GetClassJobLevel(job) >= questInfo.Level);
    }

    public short GetClassJobLevel(Job classJob) => state.GetClassJobLevel(classJob);

    public GrandCompany GetGrandCompany() => (GrandCompany)state.GrandCompany;
    public EGrandCompanyRank GetGrandCompanyRank() => (EGrandCompanyRank)state.GrandCompanyRank;

    public bool IsMainScenarioComplete() => IsQuestComplete(catalog.LastMainScenarioQuestId);
}
