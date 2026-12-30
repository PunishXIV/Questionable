using System.Collections.ObjectModel;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;
namespace Questionable.Data;

[RegisterSingleton]
internal sealed class ClassJobUtils
{
    private readonly Configuration _configuration;

    public readonly ReadOnlyCollection<(Job ClassJob, int Category)> SortedJobs;

    public ClassJobUtils(
        Configuration configuration,
        IDataManager dataManager)
    {
        _configuration = configuration;

        SortedJobs = dataManager.GetExcelSheet<ClassJob>()
            .Select(x => (ClassJob: (Job)x.RowId, Priority: x.UIPriority))
            .OrderBy(x => x.Priority)
            .Select(x => (x.ClassJob, x.Priority / 10))
            .ToList()
            .AsReadOnly();
    }

    public IEnumerable<Job> AsIndividualJobs(EExtendedClassJob classJob, ElementId? referenceQuest, int? questLevel = null)
    {
        return classJob switch
        {
            EExtendedClassJob.Gladiator => [Job.GLA],
            EExtendedClassJob.Pugilist => [Job.PGL],
            EExtendedClassJob.Marauder => [Job.MRD],
            EExtendedClassJob.Lancer => [Job.LNC],
            EExtendedClassJob.Archer => [Job.ARC],
            EExtendedClassJob.Conjurer => [Job.CNJ],
            EExtendedClassJob.Thaumaturge => [Job.THM],
            EExtendedClassJob.Carpenter => [Job.CRP],
            EExtendedClassJob.Blacksmith => [Job.BSM],
            EExtendedClassJob.Armorer => [Job.ARM],
            EExtendedClassJob.Goldsmith => [Job.GSM],
            EExtendedClassJob.Leatherworker => [Job.LTW],
            EExtendedClassJob.Weaver => [Job.WVR],
            EExtendedClassJob.Alchemist => [Job.ALC],
            EExtendedClassJob.Culinarian => [Job.CUL],
            EExtendedClassJob.Miner => [Job.MIN],
            EExtendedClassJob.Botanist => [Job.BTN],
            EExtendedClassJob.Fisher => [Job.FSH],
            EExtendedClassJob.Paladin => [Job.PLD],
            EExtendedClassJob.Monk => [Job.MNK],
            EExtendedClassJob.Warrior => [Job.WAR],
            EExtendedClassJob.Dragoon => [Job.DRG],
            EExtendedClassJob.Bard => [Job.BRD],
            EExtendedClassJob.WhiteMage => [Job.WHM],
            EExtendedClassJob.BlackMage => [Job.BLM],
            EExtendedClassJob.Arcanist => [Job.ACN],
            EExtendedClassJob.Summoner => [Job.SMN],
            EExtendedClassJob.Scholar => [Job.SCH],
            EExtendedClassJob.Rogue => [Job.ROG],
            EExtendedClassJob.Ninja => [Job.NIN],
            EExtendedClassJob.Machinist => [Job.MCH],
            EExtendedClassJob.DarkKnight => [Job.DRK],
            EExtendedClassJob.Astrologian => [Job.AST],
            EExtendedClassJob.Samurai => [Job.SAM],
            EExtendedClassJob.RedMage => [Job.RDM],
            EExtendedClassJob.BlueMage => [Job.BLU],
            EExtendedClassJob.Gunbreaker => [Job.GNB],
            EExtendedClassJob.Dancer => [Job.DNC],
            EExtendedClassJob.Reaper => [Job.RPR],
            EExtendedClassJob.Sage => [Job.SGE],
            EExtendedClassJob.Viper => [Job.VPR],
            EExtendedClassJob.Pictomancer => [Job.PCT],
            EExtendedClassJob.Beastmaster => [Job.BST],

            EExtendedClassJob.DoW => Enum.GetValues<Job>().Where(JobExtensions.DealsPhysicalDamage),
            EExtendedClassJob.DoM => Enum.GetValues<Job>().Where(JobExtensions.DealsMagicDamage),
            EExtendedClassJob.DoH => Enum.GetValues<Job>().Where(JobExtensions.IsCrafter),
            EExtendedClassJob.DoL => Enum.GetValues<Job>().Where(JobExtensions.IsGatherer),
            EExtendedClassJob.ConfiguredCombatJob => LookupConfiguredJob(EExtendedClassJob.ConfiguredCombatJob, questLevel) is var combatJob &&
                                                     combatJob != Job.ADV
                ? [combatJob]
                : [],
            EExtendedClassJob.QuestStartJob => LookupQuestStartJob(referenceQuest) is var startJob &&
                                               startJob != Job.ADV
                ? [startJob]
                : [],
            EExtendedClassJob.ConfiguredCraftingJob => LookupConfiguredJob(EExtendedClassJob.DoH) is var craftJob &&
                                                       craftJob != Job.ADV
                ? [craftJob]
                : [],
            EExtendedClassJob.ConfiguredGatheringJob => LookupConfiguredJob(EExtendedClassJob.DoL) is var gatherJob &&
                                                        gatherJob != Job.ADV
                ? [gatherJob]
                : [],

            var _ => throw new ArgumentOutOfRangeException(nameof(classJob), classJob, message: null),
        };
    }

    internal Job LookupConfiguredJob(EExtendedClassJob jobType, int? questLevel = null)
    {
        Job configuredJob;
        if (jobType is EExtendedClassJob.ConfiguredCombatJob)
            configuredJob = _configuration.General.CombatJob;
        else if (jobType is EExtendedClassJob.DoH)
            configuredJob = _configuration.General.CraftingJob;
        else if (jobType is EExtendedClassJob.DoL)
            configuredJob = _configuration.General.GatheringJob;
        else
            return (ushort)jobType < Enum.GetNames(typeof(Job)).Length ? (Job)jobType : Job.ADV;
        List<(Job ClassJob, short Level, short ItemLevel)> jobGearSets = [.. GetJobGearSets(jobType is EExtendedClassJob.ConfiguredCombatJob)
            .Where(x => jobType switch
            {
                EExtendedClassJob.DoH => x.ClassJob.IsCrafter(),
                EExtendedClassJob.DoL => x.ClassJob is Job.MIN or Job.BTN,
                _ => true,
            })];
        HashSet<Job> jobsWithGearSet = jobGearSets
            .Select(x => x.ClassJob)
            .Distinct()
            .ToHashSet();

        if (configuredJob != Job.ADV)
        {
            if (jobsWithGearSet.Contains(configuredJob))
                return configuredJob;

            Job baseClass = Enum.GetValues<Job>()
                .SingleOrDefault(x => x.IsClass() && x.AsJob() == configuredJob);
            if (baseClass != Job.ADV && jobsWithGearSet.Contains(baseClass))
                return baseClass;
        }

        List<Job> bestFirst = [.. jobGearSets
            .OrderByDescending(x => CanEquip(x.ClassJob))
            .ThenBy(x => _configuration.General.LowestCombatJob && IsLimited(x.ClassJob))
            .ThenByDescending(x => x.Level)
            .ThenByDescending(x => x.ItemLevel)
            .ThenByDescending(x => x.ClassJob switch
            {
                var _ when x.ClassJob.IsClass() => 0,
                var _ when x.ClassJob.IsCaster() => 50,
                var _ when x.ClassJob.IsPhysicalRanged() => 40,
                var _ when x.ClassJob.IsMelee() => 30,
                var _ when x.ClassJob.IsTank() => 20,
                var _ when x.ClassJob.IsHealer() => 10,
                var _ => 0,
            })
            .Select(x => x.ClassJob)];
        if (jobType is EExtendedClassJob.ConfiguredCombatJob && _configuration.General.LowestCombatJob &&
            questLevel is { } level && LowestQuestJob(bestFirst, level, x => x.Level(), CanEquip) is var lowest &&
            lowest != Job.ADV)
            return lowest;

        return bestFirst.FirstOrDefault();
    }

    internal static Job LowestCombatJob(IEnumerable<Job> acceptableJobs, Func<Job, short> level, Func<Job, bool> canEquip, bool damageFirst = false) =>
        acceptableJobs.Where(x => x is not (>= Job.CRP and <= Job.FSH) && canEquip(x))
            .OrderBy(x => damageFirst && !(x.IsMelee() || x.IsPhysicalRanged() || x.IsCaster())).ThenBy(level).FirstOrDefault();

    // These two can't queue for the duties a quest may need.
    private static bool IsLimited(Job job) => job is Job.BLU or Job.BST;

    internal static Job LowestQuestJob(IEnumerable<Job> jobs, int questLevel, Func<Job, short> level, Func<Job, bool> canEquip) =>
        LowestCombatJob(jobs.Where(x => !IsLimited(x) && level(x) >= questLevel), level, canEquip);

    internal unsafe Job? StoryJobToSwitchTo()
    {
        Job current = (Job)PlayerState.Instance()->CurrentClassJobId;
        bool onCombatJob = !current.IsCrafter() && !current.IsGatherer();
        if (onCombatJob && !_configuration.General.LowestCombatJob)
            return null;

        Job combatJob = LookupConfiguredJob(EExtendedClassJob.ConfiguredCombatJob);
        return combatJob == Job.ADV || onCombatJob && combatJob.Level() <= current.Level() ? null : combatJob;
    }

    internal unsafe ReadOnlyCollection<(Job ClassJob, short Level, short ItemLevel)> GetJobGearSets(bool combatOnly = true)
    {
        List<(Job, short, short)> jobs = [];

        PlayerState* playerState = PlayerState.Instance();
        RaptureGearsetModule* gearsetModule = RaptureGearsetModule.Instance();
        if (playerState == null || gearsetModule == null)
            return jobs.AsReadOnly();

        for (int i = 0; i < 100; ++i)
        {
            RaptureGearsetModule.GearsetEntry* gearset = gearsetModule->GetGearset(i);
            if (gearset->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists))
            {
                Job classJob = (Job)gearset->ClassJob;
                if (combatOnly && (classJob.IsCrafter() || classJob.IsGatherer()))
                    continue;

                short level = classJob.Level();
                if (level == 0)
                    continue;

                short itemLevel = gearset->ItemLevel;
                jobs.Add((classJob, level, itemLevel));
            }
        }

        return jobs.AsReadOnly();
    }

    internal unsafe Job LookupQuestStartJob(ElementId? elementId)
    {
        ArgumentNullException.ThrowIfNull(elementId);

        if (elementId is QuestId questId && QuestManager.Instance()->IsQuestAccepted(questId.Value))
        {
            QuestWork* questWork = QuestManager.Instance()->GetQuestById(questId.Value);
            if (questWork->AcceptClassJob != 0)
                return (Job)questWork->AcceptClassJob;
        }

        return Job.ADV;
    }

    private static readonly Dictionary<Job, (Job, ushort)> JobStones = new() {
                { Job.GLA, (Job.PLD, 4542) },
                { Job.PGL, (Job.MNK, 4543) },
                { Job.MRD, (Job.WAR, 4544) },
                { Job.LNC, (Job.DRG, 4545) },
                { Job.ARC, (Job.BRD, 4546) },
                { Job.CNJ, (Job.WHM, 4547) },
                { Job.THM, (Job.BLM, 4548) },
                { Job.ACN, (Job.SMN, 4549) },
                { Job.ROG, (Job.NIN, 7886) },
            };
    internal static Job FollowUpJob(Job classJob, Job arcanistJob) =>
        classJob == Job.ACN ? (arcanistJob == Job.SCH ? Job.SCH : Job.SMN) : classJob.AsJob();

    // Soul of the Scholar; quest 1098 equips it, 1097 swaps out Summoner's 4549.
    private const ushort ScholarStone = 4550;

    internal static (Job Job, ushort Item)? JobStoneFor(Job classJob, Job arcanistJob) =>
        classJob == Job.ACN && arcanistJob == Job.SCH ? (Job.SCH, ScholarStone)
        : JobStones.TryGetValue(classJob, out var value) ? value : null;

    internal static Job? CrystalJob(uint item) =>
        item == ScholarStone ? Job.SCH : JobStones.Values.Where(x => x.Item2 == item).Select(x => (Job?)x.Item1).FirstOrDefault();

    internal static Job ClassOf(Job job) =>
        job == Job.SCH ? Job.ACN : JobStones.FirstOrDefault(x => x.Value.Item1 == job).Key;

    public static (Job?, ushort?) ClassToJobStone(Job classJob)
    {
        if (JobStoneFor(classJob, Configuration.Instance().General.ArcanistJob) is var (job, item))
        {
            bool hasStone = false;
            unsafe
            {
                InventoryManager* inventoryManager = InventoryManager.Instance();
                if (inventoryManager->GetInventoryItemCount(item) > 0)
                    hasStone = true;
            }
            if (hasStone)
            {
                return (job, item);
            }
        }
        return (null, null);
    }

    // The game prints an error for every refused try.
    private static readonly ConditionFlag[] SwitchBlockers =
    [
        ConditionFlag.InCombat, ConditionFlag.Casting, ConditionFlag.Occupied, ConditionFlag.Occupied30,
        ConditionFlag.Occupied33, ConditionFlag.Occupied38, ConditionFlag.Occupied39, ConditionFlag.OccupiedInEvent,
        ConditionFlag.OccupiedInQuestEvent, ConditionFlag.OccupiedInCutSceneEvent, ConditionFlag.OccupiedSummoningBell,
        ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Gathering,
        ConditionFlag.ExecutingGatheringAction, ConditionFlag.Fishing, ConditionFlag.Jumping,
        ConditionFlag.MountOrOrnamentTransition, ConditionFlag.WatchingCutscene,
    ];

    public static bool CanSwitchJob => !SwitchBlockers.Any(x => Svc.Condition[x]);

    public unsafe bool SwitchJob(Job classJob)
    {
        if (PlayerState.Instance()->CurrentClassJobId == (uint)classJob)
            return true;

        RaptureGearsetModule.GearsetEntry* gearset = FindGearset(classJob);
        if (gearset == null)
            return false;

        if (CanSwitchJob && EzThrottler.Throttle("EquipGearset", 2000))
            RaptureGearsetModule.Instance()->EquipGearset(gearset->Id);
        return true;
    }

    public static unsafe bool CanEquip(Job classJob)
    {
        if (PlayerState.Instance()->CurrentClassJobId == (uint)classJob)
            return true;

        RaptureGearsetModule.GearsetEntry* gearset = FindGearset(classJob);
        return gearset != null && HasMainHand(gearset->Items[0].ItemId);
    }

    private static unsafe RaptureGearsetModule.GearsetEntry* FindGearset(Job classJob)
    {
        RaptureGearsetModule* gearsetModule = RaptureGearsetModule.Instance();
        if (gearsetModule == null)
            return null;

        RaptureGearsetModule.GearsetEntry* first = null;
        for (int i = 0; i < 100; ++i)
        {
            RaptureGearsetModule.GearsetEntry* gearset = gearsetModule->GetGearset(i);
            if (!gearset->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists) || gearset->ClassJob != (byte)classJob)
                continue;

            if (HasMainHand(gearset->Items[0].ItemId))
                return gearset;
            if (first == null)
                first = gearset;
        }
        return first;
    }

    // The game only equips a main hand from these two places, never from the bags.
    private static unsafe bool HasMainHand(uint mainHand)
    {
        InventoryManager* inventory = InventoryManager.Instance();
        InventoryContainer* equipped = inventory->GetInventoryContainer(InventoryType.EquippedItems);
        InventoryContainer* armory = inventory->GetInventoryContainer(InventoryType.ArmoryMainHand);
        return equipped != null && equipped->Items != null && ContainsItem(new(equipped->Items, 1), mainHand) ||
               armory != null && armory->Items != null && ContainsItem(new(armory->Items, armory->Size), mainHand);
    }

    internal static bool ContainsItem(ReadOnlySpan<InventoryItem> items, uint gearsetItem)
    {
        foreach (ref readonly InventoryItem item in items)
        {
            uint itemId = item.ItemId;
            if (itemId != 0 && (item.Flags & InventoryItem.ItemFlags.HighQuality) != 0)
                itemId += 1_000_000;
            if (itemId != 0 && itemId == gearsetItem)
                return true;
        }
        return false;
    }
}
