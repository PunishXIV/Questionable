using System.Collections.Immutable;
using ECommons.ExcelServices;
using Lumina.Excel.Sheets;
using ExcelQuest = Lumina.Excel.Sheets.Quest;
using GrandCompany = FFXIVClientStructs.FFXIV.Client.UI.Agent.GrandCompany;
using QQuestId = Questionable.Model.Questing.QuestId;

namespace Questionable.Domain;

internal sealed class QuestInfo : IQuestInfo
{
    // XIVAPI's formula with ParamGrow at the quest level.
    internal static uint ScaleExperience(ushort expFactor, ushort scaledQuestXp, byte questExpModifier) =>
        (uint)((ulong)expFactor * scaledQuestXp * questExpModifier / 100);

    public QuestInfo(ExcelQuest quest, uint newGamePlusChapter, JournalGenreOverrides journalGenreOverrides,
        IEnumerable<Item> tripleTriadCardItems, uint experience)
    {
        QuestId = QQuestId.FromRowId(quest.RowId);
        Experience = experience;
        Gil = quest.GilReward;

        string suffix = QuestId.Value switch
        {
            85 => " (Lancer)",
            108 => " (Marauder)",
            109 => " (Arcanist)",
            123 => " (Archer)",
            124 => " (Conjurer)",
            568 => " (Gladiator)",
            569 => " (Pugilist)",
            570 => " (Thaumaturge)",
            673 => " (Ul'dah)",
            674 => " (Limsa-Gridania)",
            1432 => " (Gridania)",
            1433 => " (Limsa)",
            1434 => " (Ul'dah)",
            var _ => "",
        };

        Name = string.Create(CultureInfo.CurrentCulture, $"{quest.Name}{suffix}");
        BaseName = Name;
        Dictionary<ushort, ushort> levelOverrides = new() {
            { 5492, 16 }, // BST Hearts Aligned
        };
        Level = levelOverrides.TryGetValue(QuestId.Value, out ushort requiredLevel) ? requiredLevel : quest.ClassJobLevel[0];
        IssuerDataId = quest.IssuerStart.RowId;
        TargetEnd = quest.TargetEnd.RowId;
        IssuerLocation = new(quest.IssuerLocation.Value);
        IsRepeatable = quest.IsRepeatable;
        RepeatsAnytime = quest.IsRepeatable && quest.RepeatIntervalType == 0;
        PreviousQuests =
            new List<PreviousQuestInfo>
                {
                    new(ReplaceOldQuestId(QQuestId.FromRowId(quest.PreviousQuest[0].RowId)), quest.Unknown7),
                    new(ReplaceOldQuestId(QQuestId.FromRowId(quest.PreviousQuest[1].RowId))),
                    new(ReplaceOldQuestId(QQuestId.FromRowId(quest.PreviousQuest[2].RowId))),
                }
                .Where(x => x.QuestId.Value != 0)
                .ToImmutableList();
        PreviousQuestJoin = (EQuestJoin)quest.PreviousQuestJoin;
        QuestLocks = quest.QuestLock
            .Select(x => QQuestId.FromRowId(x.RowId))
            .Where(x => x.Value != 0)
            .ToImmutableList();
        QuestLockJoin = (EQuestJoin)quest.QuestLockJoin;

        ValueTuple<uint?, ushort?> genreAndSortKey = QuestId.Value switch
        {
            >= 1119 and <= 1127 or 1579 => (journalGenreOverrides.ARelicRebornQuests, 0),
            >= 4196 and <= 4209 => (journalGenreOverrides.ThavnairSideQuests, null),
            4173 => (journalGenreOverrides.RadzAtHanSideQuests, null),
            var _ => (quest.JournalGenre.ValueNullable?.RowId, null),
        };
        JournalGenre = genreAndSortKey.Item1;
        SortKey = genreAndSortKey.Item2 ?? quest.SortKey;

        IsMainScenarioQuest = quest.JournalGenre.ValueNullable?.Icon == 61412;
        CanCancel = quest.CanCancel;
        NumSequences = quest.TodoParams[0].ToDoCompleteSeq;
        ToDoLocations = quest.TodoParams.SelectMany(param => param.ToDoLocation).Where(rowRef => rowRef.RowId != 0).Select(rowRef => new SheetLevel(rowRef.Value)).ToList();
        CompletesInstantly = quest.TodoParams[0].ToDoCompleteSeq == 0;
        ActionUnlock = quest.GeneralActionReward.Where(x => x.RowId != 0).Select(x => x.Value.Name.ToString(null, CultureInfo.CurrentCulture)).ToList();
        InstanceContentUnlock = (ushort)quest.InstanceContentUnlock.RowId;
        PreviousInstanceContent = quest.InstanceContent.Select(x => (ushort)x.RowId).Where(x => x != 0).ToList();
        PreviousInstanceContentJoin = (EQuestJoin)quest.InstanceContentJoin;
        CfcUnlock = quest.InstanceContentUnlock.RowId != 0 ? quest.InstanceContentUnlock.ValueNullable?.ContentFinderCondition.ValueNullable : null;
        GrandCompany = (GrandCompany)quest.GrandCompany.RowId;
        GrandCompanyRank = (EGrandCompanyRank)quest.GrandCompanyRank.RowId;
        AlliedSociety = (EAlliedSociety)quest.BeastTribe.RowId;
        AlliedSocietyQuestGroup = quest.DailyQuestPool;
        AlliedSocietyRank = (EAlliedSocietyRank)quest.BeastReputationRank.RowId;
        // 65535: needs a full bar; 0: open as soon as the rank is reached (3800-3805).
        NeedsFullReputation = quest.BeastReputationValue == ushort.MaxValue;
        SocietyRepValue = quest.ReputationReward;
        ClassJobs = QuestInfoUtils.AsList(quest.ClassJobCategory0.ValueNullable!);
        ClassJobCategory = quest.ClassJobCategory0.Value;
        IsSeasonalEvent = quest.Festival.RowId != 0;
        FestivalId = (ushort)quest.Festival.RowId;
        FestivalBegin = quest.FestivalBegin;
        FestivalEnd = quest.FestivalEnd;
        if (quest.MountRequired.RowId != 0)
            Prerequisites.Add(new MountsPrerequisite((ushort)quest.MountRequired.RowId));
        if (quest.SatisfactionNpc.RowId != 0 && quest.SatisfactionLevel != 0)
            Prerequisites.Add(new DeliveryRankPrerequisite((byte)quest.SatisfactionNpc.RowId, quest.SatisfactionLevel));
        NewGamePlusChapter = newGamePlusChapter;
        ClassUnlock = (Job)quest.ClassJobUnlock.RowId;
        NotForFirstClass = quest.Unknown9 == 4;
        MoogleDeliveryLevel = (byte)quest.DeliveryQuest.RowId;
        ItemRewardsRaw = quest.OptionalItemReward
            .Where(x => x.RowId > 0)
            .Select(x => x.RowId)
            .ToList();
        ItemRewards = quest.Reward.Where(x => x.RowId > 0 && x.Is<Item>())
            .Select(x => x.GetValueOrDefault<Item>())
            .Where(x => x != null)
            .Cast<Item>()
            .Where(x => x.IsUntradable)
            .Select(x => ItemReward.Create(x, QuestId))
            .Where(x => x != null)
            .Cast<ItemReward>()
            .ToList();
        TripleTriadCardRewards = tripleTriadCardItems
            .Select(item => ItemReward.Create(item, QuestId))
            .OfType<ItemReward>().ToList();
        Expansion = (EExpansionVersion)quest.Expansion.RowId;
        AvailableIcon = quest.EventIconType.ValueNullable?.NpcIconAvailable + 1;
        ActiveIcon = AvailableIcon + 2;
        CompleteIcon = AvailableIcon + 4;
        InvalidIcon = quest.EventIconType.ValueNullable?.NpcIconInvalid + 1;
    }
    public uint? AvailableIcon { get; private set; }
    public uint? ActiveIcon { get; private set; }
    public uint? CompleteIcon { get; private set; }
    public uint? InvalidIcon { get; private set; }
    public ImmutableList<QQuestId> QuestLocks { get; private set; }
    public EQuestJoin QuestLockJoin { get; private set; }
    public List<string> ActionUnlock { get; }
    public ContentFinderCondition? CfcUnlock { get; }
    public ushort InstanceContentUnlock { get; }
    public List<ushort> PreviousInstanceContent { get; }
    public EQuestJoin PreviousInstanceContentJoin { get; }
    public byte NumSequences { get; }
    public List<SheetLevel> ToDoLocations { get; }
    public bool CompletesInstantly { get; }
    public GrandCompany GrandCompany { get; }
    public EGrandCompanyRank GrandCompanyRank { get; }
    public byte AlliedSocietyQuestGroup { get; }
    public EAlliedSocietyRank AlliedSocietyRank { get; }
    public bool NeedsFullReputation { get; }
    public ushort SocietyRepValue { get; }
    public uint Experience { get; }
    public uint Gil { get; }
    public bool IsSeasonalEvent { get; }
    public ushort FestivalId { get; }
    public ushort FestivalBegin { get; }
    public ushort FestivalEnd { get; }

    public bool IsRunning(IReadOnlyList<(ushort Id, ushort Phase)> festivals) =>
        festivals.Any(x => x.Id == FestivalId && x.Phase >= FestivalBegin && (FestivalEnd == 0 || x.Phase < FestivalEnd));
    public uint NewGamePlusChapter { get; }
    public Job ClassUnlock { get; }
    public bool NotForFirstClass { get; }
    public byte MoogleDeliveryLevel { get; }
    public bool IsMoogleDeliveryQuest => JournalGenre == 87;
    public IReadOnlyList<uint> ItemRewardsRaw { get; }
    public IReadOnlyList<ItemReward> ItemRewards { get; }
    public IReadOnlyList<ItemReward> TripleTriadCardRewards { get; }

    public ElementId QuestId { get; }
    public string Name { get; }
    public string BaseName { get; }
    public ushort Level { get; }
    public uint IssuerDataId { get; }
    public uint TargetEnd { get; }
    public SheetLevel IssuerLocation { get; }
    public bool IsRepeatable { get; }
    public bool RepeatsAnytime { get; }
    public ImmutableList<PreviousQuestInfo> PreviousQuests { get; private set; }
    public EQuestJoin PreviousQuestJoin { get; }
    public uint? JournalGenre { get; set; }
    public ushort SortKey { get; set; }
    public bool IsMainScenarioQuest { get; }
    public bool CanCancel { get; }
    public EAlliedSociety AlliedSociety { get; }
    public IReadOnlyList<Job> ClassJobs { get; }
    public ClassJobCategory ClassJobCategory { get; }
    public EExpansionVersion Expansion { get; }
    public string SimplifiedName => BaseName
        .Replace(".", "", StringComparison.Ordinal)
        .Replace("*", "", StringComparison.Ordinal)
        .Replace("\"", "", StringComparison.Ordinal)
        .Replace("/", "", StringComparison.Ordinal)
        .Replace("\\", "", StringComparison.Ordinal)
        .Replace("<", "", StringComparison.Ordinal)
        .Replace(">", "", StringComparison.Ordinal)
        .Replace("|", "", StringComparison.Ordinal)
        .Replace(":", "", StringComparison.Ordinal)
        .Replace("?", "", StringComparison.Ordinal)
        .TrimStart(SeIconChar.QuestSync.ToIconChar(), SeIconChar.QuestRepeatable.ToIconChar(), ' ');

    private static QuestId ReplaceOldQuestId(QuestId questId)
    {
        return questId.Value switch
        {
            524 => new(4522),
            var _ => questId,
        };
    }

    public List<QuestPrerequisite> Prerequisites { get; } = [];

    public void AddPreviousQuest(PreviousQuestInfo previous) => PreviousQuests = [.. PreviousQuests, previous];

    public void AddQuestLocks(EQuestJoin join, params QuestId[] questIds)
    {
        if (QuestLocks.Count > 0 && QuestLockJoin != join)
            throw new InvalidOperationException();

        QuestLockJoin = join;
        QuestLocks = [.. QuestLocks, .. questIds];
    }

    public readonly struct SheetLevel(Level level)
    {
        public readonly Vector3 Position = level.AsVector3();
        public readonly RowRef Object => level.Object;
        public readonly uint TerritoryId => level.Territory.RowId;
        public readonly float X => Position.X;
        public readonly float Y => Position.Y;
        public readonly float Z => Position.Z;
        public readonly TerritoryType Territory => Svc.Data.GetExcelSheet<TerritoryType>().GetRow(level.Territory.RowId);
        public readonly Map Map => Svc.Data.GetExcelSheet<Map>().GetRow(level.Map.RowId);
        public readonly Vector3 MapCoords => new(
                WorldPositionToMapCoord(X, Map.SizeFactor, Map.OffsetX),
                0f,
                WorldPositionToMapCoord(Z, Map.SizeFactor, Map.OffsetY)
        );
        public override string? ToString() => $"SheetLevel({X:F2}, {Y:F2}, {Z:F2}, {Territory.RowId}, {Map.RowId}, {MapCoords})";
        private static float WorldPositionToMapCoord(float value, ushort scale, short offset)
            => 41f * ((MathF.Truncate(value) + offset) * (scale / 100f) + 1024f - 1) / 2048f / (scale / 100f) + 1;
    }

    public enum EGrandCompanyRank
    {
        None,
        PrivateThirdClass,
        PrivateSecondClass,
        PrivateFirstClass,
        Corporal,
        SergeantThirdClass,
        SergeantSecondClass,
        SergeantFirstClass,
        ChiefSergeant,
        SecondLieutenant,
        FirstLieutenant,
        Captain,
        SecondCommander,
        FirstCommander,
        HighCommander,
        RearMarshal,
        ViceMarshal,
        Marshal,
        GrandMarshal,
        Champion,
    }
}
