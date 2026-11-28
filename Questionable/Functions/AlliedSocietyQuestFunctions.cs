using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
namespace Questionable.Functions;

[RegisterSingleton]
internal sealed class AlliedSocietyQuestFunctions
{
    private readonly Dictionary<EAlliedSociety, byte> _lastSeenRank = [];
    private readonly Dictionary<(uint NpcDataId, byte Seed, bool OutranksAll, bool RankedUp), List<QuestId>> _dailyQuests = [];
    private readonly ILogger<AlliedSocietyQuestFunctions> _logger;
    private readonly QuestData _questData;
    private readonly QuestRegistry _questRegistry;
    private readonly Dictionary<EAlliedSociety, List<NpcData>> _npcsBySociety = [];

    public unsafe AlliedSocietyQuestFunctions(QuestData questData, QuestRegistry questRegistry, ILogger<AlliedSocietyQuestFunctions> logger)
    {
        _questData = questData;
        _questRegistry = questRegistry;
        _logger = logger;
        Initialize();
    }

    public void Initialize()
    {
        foreach (EAlliedSociety alliedSociety in Enum.GetValues<EAlliedSociety>().Where(x => x != EAlliedSociety.None))
        {
            List<QuestInfo> allQuests = _questData.GetAllByAlliedSociety(alliedSociety);
            Dictionary<uint, List<QuestInfo>> questsByIssuer = allQuests
                .Where(x => x.IsRepeatable)
                .GroupBy(x => x.IssuerDataId)
                .ToDictionary(x => x.Key,
                    x => x.OrderBy(y => y.AlliedSocietyQuestGroup == 3).ThenBy(y => y.QuestId).ToList());
            foreach ((uint issuerDataId, List<QuestInfo> quests) in questsByIssuer)
            {
                NpcData npcData = new()
                { IssuerDataId = issuerDataId, AllQuests = quests };
                if (_npcsBySociety.TryGetValue(alliedSociety, out List<NpcData>? existingNpcs))
                    existingNpcs.Add(npcData);
                else
                    _npcsBySociety[alliedSociety] = [npcData];
            }
        }
    }

    public unsafe void Reload()
    {
        foreach ((uint NpcDataId, byte Seed, bool OutranksAll, bool RankedUp) item in _dailyQuests.Keys)
            _dailyQuests.Remove(item);
    }

    public EAlliedSociety[] GetAlliedSocieties() =>
        UnlockQuests
            .Where(s => ((QuestInfo)_questData.GetQuestInfo(new QuestId(s.Value))).Expansion <= _questRegistry.CharacterExpansion)
            .Select(s => s.Key)
            .ToArray();

    public static readonly Dictionary<EAlliedSociety, ushort> UnlockQuests = new()
    {
        [EAlliedSociety.Amaljaa] = 1217,
        [EAlliedSociety.Sylphs] = 1252,
        [EAlliedSociety.Kobolds] = 1320,
        [EAlliedSociety.Sahagin] = 1374,
        [EAlliedSociety.Ixal] = 1486,
        [EAlliedSociety.VanuVanu] = 2164,
        [EAlliedSociety.Vath] = 2255,
        [EAlliedSociety.Moogles] = 2320,
        [EAlliedSociety.Kojin] = 2973,
        [EAlliedSociety.Ananta] = 3036,
        [EAlliedSociety.Namazu] = 3096,
        [EAlliedSociety.Pixies] = 3683,
        [EAlliedSociety.Qitari] = 3794,
        [EAlliedSociety.Dwarves] = 3896,
        [EAlliedSociety.Arkasodara] = 4545,
        [EAlliedSociety.Omicrons] = 4601,
        [EAlliedSociety.Loporrits] = 4681,
        [EAlliedSociety.YokHuy] = 5330,
        [EAlliedSociety.MamoolJa] = 5255,
        [EAlliedSociety.Pelupelu] = 5193,
    };

    public unsafe List<QuestId> GetAvailableQuests(EAlliedSociety alliedSociety)
    {
        byte rankData = QuestManager.Instance()->BeastReputation[(int)alliedSociety - 1].Rank;
        byte currentRank = (byte)(rankData & 0x7F);
        if (currentRank == 0)
            return [];

        bool rankedUp = (rankData & 0x80) != 0;
        byte seed = QuestManager.Instance()->DailyQuestSeed;
        List<QuestId> result = [];
        foreach (NpcData npcData in _npcsBySociety[alliedSociety])
        {
            bool outranksAll = npcData.AllQuests.All(x => currentRank > (byte)x.AlliedSocietyRank);
            (uint NpcDataId, byte seed, bool outranksAll, bool rankedUp) key = (NpcDataId: npcData.IssuerDataId, seed, outranksAll, rankedUp);
            bool rankChanged = _lastSeenRank.ContainsKey(alliedSociety) && _lastSeenRank[alliedSociety] != currentRank;
            if (rankChanged)
                Reload();
            if (_dailyQuests.TryGetValue(key, out List<QuestId>? questIds))
                result.AddRange(questIds);
            else
            {
                List<QuestId> quests = [];
                foreach ((byte rank, bool newRank) in Pools(currentRank, rankedUp))
                    quests.AddRange(CalculateAvailableQuests(npcData.AllQuests, seed,
                        npcData.AllQuests.All(x => rank > (byte)x.AlliedSocietyRank), rank, newRank));
                quests = [.. quests.Distinct()];
                _logger.LogInformation("Available for {Tribe} (Seed: {Seed}, Issuer: {IssuerId}, RankedUp: {RankedUp}): {Quests}", alliedSociety, seed, npcData.IssuerDataId, rankedUp, string.Join(", ", quests));

                _dailyQuests[key] = quests;
                result.AddRange(quests);
                _lastSeenRank[alliedSociety] = currentRank;
            }
        }

        return result;
    }

    public unsafe EAlliedSocietyRank? NewRankToday(EAlliedSociety alliedSociety)
    {
        byte rankData = QuestManager.Instance()->BeastReputation[(int)alliedSociety - 1].Rank;
        byte rank = (byte)(rankData & 0x7F);
        return Pools(rank, (rankData & 0x80) != 0).Count > 1 ? (EAlliedSocietyRank)rank : null;
    }

    // On a rank-up day the giver still offers the set rolled at reset with the old rank, next to the new rank's quests.
    internal static List<(byte Rank, bool NewRank)> Pools(byte currentRank, bool rankedUp) =>
        rankedUp && currentRank > 1 ? [((byte)(currentRank - 1), false), (currentRank, true)] : [(currentRank, false)];

    private static List<QuestId> CalculateAvailableQuests(List<QuestInfo> allQuests, byte seed, bool outranksAll,
        byte currentRank, bool rankedUp)
    {
        List<QuestInfo> eligible = [.. allQuests.Where(q => IsEligible(q, (EAlliedSocietyRank)currentRank, rankedUp))];
        List<QuestInfo> available = [];
        if (eligible.Count == 0)
            return [];

        Rng rng = new(seed);
        if (outranksAll)
        {
            for (int i = 0, count = Math.Min(eligible.Count, 3); i < count; ++i)
            {
                int index = rng.Next(eligible.Count);
                while (available.Contains(eligible[index]))
                {
                    index = (index + 1) % eligible.Count;
                }

                available.Add(eligible[index]);
            }
        }
        else
        {
            int firstExclusive = eligible.FindIndex(q => q.AlliedSocietyQuestGroup == 3);
            if (firstExclusive >= 0)
                available.Add(eligible[firstExclusive + rng.Next(eligible.Count - firstExclusive)]);
            else
                firstExclusive = eligible.Count;
            for (int i = available.Count, count = Math.Min(firstExclusive, 3); i < count; ++i)
            {
                int index = rng.Next(firstExclusive);
                while (available.Contains(eligible[index]))
                {
                    index = (index + 1) % firstExclusive;
                }

                available.Add(eligible[index]);
            }
        }

        return available.Select(x => (QuestId)x.QuestId).ToList();
    }

    private static bool IsEligible(QuestInfo questInfo, EAlliedSocietyRank currentRank, bool rankedUp) =>
        rankedUp ? questInfo.AlliedSocietyRank == currentRank : questInfo.AlliedSocietyRank <= currentRank;

    private sealed class NpcData
    {
        public required uint IssuerDataId { get; init; }
        public required List<QuestInfo> AllQuests { get; init; } = [];
    }

    private record struct Rng(uint S0, uint S1 = 0, uint S2 = 0, uint S3 = 0)
    {
        public int Next(int range)
        {
            (S0, S1, S2, S3) = (S3, Transform(S0, S1), S1, S2);
            return (int)(S1 % range);
        }

        private static uint Transform(uint s0, uint s1)
        {
            uint temp = s0 ^ (s0 << 11);
            return s1 ^ temp ^ ((temp ^ (s1 >> 11)) >> 8);
        }
    }
}
