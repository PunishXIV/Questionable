using Questionable.AutoGen;
using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Questing;
using Questionable.Tests.AutoGen;
using Questionable.Tests.TestData;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestUsesTests
{
    private const uint Npc = 1000100;
    private const uint Item = 2000555;
    private const uint OtherItem = 2000556;

    private static QuestFacts Facts(byte code, Dictionary<string, uint>? symbols = null, string todo = "",
        Dictionary<string, string>? texts = null, params string[][] functions) =>
        new([(Npc, 2, 1, 255), (Npc, 2, code, 0)],
            new Dictionary<string, uint>(symbols ?? new Dictionary<string, uint>()) { ["ACTOR0"] = Npc },
            [(2, todo, 0)],
            texts ?? new Dictionary<string, string>(),
            [.. functions.Select(x => (IReadOnlySet<string>)x.ToHashSet())], []);

    private static Use Single(QuestFacts facts) =>
        Assert.Single(QuestUses.Read(facts, x => string.Equals(x, "/slap", StringComparison.Ordinal) ? EEmote.Slap : string.Equals(x, "/rally", global::System.StringComparison.Ordinal) ? EEmote.Rally : null, x => x == OtherItem));

    [Theory]
    [InlineData(8, "Item")]
    [InlineData(2, "Emote")]
    [InlineData(18, "Action")]
    [InlineData(23, "Say")]
    public void Kind_ReadsTheCode(byte code, string kind) =>
        Assert.Equal(kind, QuestUses.Kind([1, code]).ToString());

    [Fact]
    public void Talk_NotListed() =>
        Assert.Empty(QuestUses.Read(Facts(1), _ => null, _ => false));

    [Fact]
    public void Item_OnlyOneInQuest()
    {
        Use use = Single(Facts(8, new() { ["ITEM0"] = Item }));

        Assert.Equal(Item, use.ItemId);
        Assert.False(use.Ground);
    }

    [Fact]
    public void Item_ScriptNamesItWithTarget()
    {
        Use use = Single(Facts(8, new() { ["ITEM0"] = Item, ["ITEM1"] = OtherItem }, functions: [["ACTOR0", "ITEM1"], ["ITEM0"]]));

        Assert.Equal(OtherItem, use.ItemId);
        Assert.True(use.Ground);
    }

    [Fact]
    public void Item_SeveralStayUnknown()
    {
        Use use = Single(Facts(8, new() { ["ITEM0"] = Item, ["ITEM1"] = OtherItem }));

        Assert.False(use.Known);
    }

    [Fact]
    public void Item_UsableOnTarget()
    {
        QuestFacts facts = Facts(8, new() { ["ITEM0"] = Item, ["ITEM1"] = OtherItem });

        Assert.Equal(OtherItem, Single(facts with { Usable = [new(2, Npc + 1, Item), new(2, Npc, OtherItem)] }).ItemId);
        Assert.Equal(Item, Single(facts with { Usable = [new(1, Npc, OtherItem), new(2, 0, Item)] }).ItemId);
        Assert.False(Single(facts with { Usable = [new(2, 0, Item), new(2, 0, OtherItem)] }).Known);
    }

    [Fact]
    public void EmoteWithoutTarget_ById()
    {
        QuestFacts facts = new([(StageTargets.NoTarget, 2, 2, 0)], new Dictionary<string, uint> { ["EMOTE0"] = (uint)EEmote.Wave },
            [(2, "Use /slap here.", 0)], new Dictionary<string, string>(), [], []);

        Assert.Equal(EEmote.Wave, Single(facts).Emote);
        Assert.Equal(EEmote.Slap, Single(facts with { Symbols = new Dictionary<string, uint>() }).Emote);
        Assert.False(Single(facts with { Symbols = new Dictionary<string, uint>(), Todos = [(2, "Look around.", 0)] }).Known);
    }

    [Fact]
    public void Emote_ScriptBeatsTodoText()
    {
        Dictionary<string, uint> symbols = new() { ["EMOTE0"] = (uint)EEmote.Wave };

        Assert.Equal(EEmote.Wave, Single(Facts(2, symbols, todo: "Perform a /slap never seen before.")).Emote);
        Assert.False(Single(Facts(2, symbols, todo: "Search for the miners.")).Known);
    }

    [Fact]
    public void ScriptEmoteOfOtherStage_Ignored()
    {
        QuestFacts facts = Facts(2, new() { ["EMOTE0"] = (uint)EEmote.Rally }) with { Todos = [(2, "Use /slap here.", 0), (3, "Use /rally here.", 1)] };

        Assert.Equal(EEmote.Slap, Single(facts).Emote);
    }

    [Fact]
    public void Emote_FromOwnTodo()
    {
        QuestFacts facts = Facts(2) with { Todos = [(2, "Use /rally on the recruit.", 1), (2, "Use /slap on the guard.", 0)] };

        Assert.Equal(EEmote.Slap, Single(facts).Emote);
    }

    [Fact]
    public void Action_SkipsAnimations()
    {
        Use use = Single(Facts(18, new() { ["ACTION0"] = (uint)EAction.HeavyShot, ["ACTION_TIMELINE_EVENT_JOY"] = 953 }));

        Assert.Equal(EAction.HeavyShot, use.Action);
    }

    [Fact]
    public void Enemies_ByLevelRowOrId() =>
        Assert.Equal([300u], QuestUses.Enemies([3785539, 300, Npc], new Dictionary<uint, uint> { [3785539] = 300 }));

    [Fact]
    public void Emote_FromTodoText() =>
        Assert.Equal(EEmote.Slap, Single(Facts(2, todo: "Use the /slap emote on the sleeping guard.")).Emote);

    [Fact]
    public void Emote_TwoNamedStayUnknown() =>
        Assert.False(Single(Facts(2, todo: "Use /slap on the guard and /rally on the recruit.")).Known);

    [Fact]
    public void Say_LineFromScript()
    {
        QuestFacts facts = Facts(23, todo: "Say “Open sesame” to the door.", texts: new() { ["TEXT_Q_SAY_000"] = "Open sesame", ["TEXT_Q_SAY_001"] = "Open sesame" });

        Assert.False(Single(facts).Known);
        Assert.Equal("TEXT_Q_SAY_001",
            Single(facts with { Choices = [new(1, Npc, "TEXT_Q_SAY_000"), new(2, Npc, "CompareString"), new(2, Npc, "TEXT_Q_SAY_001")] }).SayKey);
    }

    [Fact]
    public void Action_ByStageAndTarget()
    {
        QuestFacts facts = Facts(18, new() { ["ACTION0"] = (uint)EAction.HeavyShot, ["ACTION1"] = (uint)EAction.Bootshine });

        Assert.False(Single(facts).Known);
        Assert.Equal(EAction.Bootshine,
            Single(facts with { Choices = [new(1, Npc, "ACTION0"), new(2, Npc + 1, "ACTION0"), new(2, Npc, "ACTION1")] }).Action);
    }

    [GameDataFact]
    public void Emote_NotFromBattleTodos()
    {
        using var gameData = new QuestGameData(GameDataFixture.ResolveSqPackDirectory(
            Environment.GetEnvironmentVariable(GameDataFixture.GamePathEnvVar), GameDataFixture.FindInstalledSqPackDirectory)!);

        Assert.All(new QuestUses(gameData).For(350), x => Assert.Equal(EEmote.Cry, x.Emote));
    }
}
