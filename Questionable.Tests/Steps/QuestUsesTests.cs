using Questionable.Data;
using Questionable.Domain;
using Questionable.Model.Questing;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class QuestUsesTests
{
    private const uint Npc = 1000100;
    private const uint Item = 2000555;
    private const uint OtherItem = 2000556;

    private static QuestFacts Facts(byte code, Dictionary<string, uint>? symbols = null, string todo = "",
        Dictionary<string, string>? texts = null, params string[][] functions) =>
        new([(Npc, 2, 1), (Npc, 2, code)],
            new Dictionary<string, uint>(symbols ?? new Dictionary<string, uint>()) { ["ACTOR0"] = Npc },
            [(2, todo)],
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
        QuestFacts facts = new([(StageTargets.NoTarget, 2, 2)], new Dictionary<string, uint> { ["EMOTE0"] = (uint)EEmote.Wave },
            [(2, "Use /slap here.")], new Dictionary<string, string>(), [], []);

        Assert.Equal(EEmote.Wave, Single(facts).Emote);
        Assert.False(Single(facts with { Symbols = new Dictionary<string, uint>() }).Known);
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
    public void Say_KeyOfQuotedLine()
    {
        Use use = Single(Facts(23, todo: "With the chat mode in Say, enter “With the Wind” to begin.",
            texts: new() { ["TEXT_Q_SYSTEM_100_062"] = "With the Wind", ["TEXT_Q_TODO_01"] = "With the Wind" }));

        Assert.Equal("TEXT_Q_SYSTEM_100_062", use.SayKey);
    }

    [Fact]
    public void Say_TwoKeysNeedTheScript()
    {
        Dictionary<string, string> texts = new() { ["TEXT_Q_SAY_000"] = "Open sesame", ["TEXT_Q_SAY_001"] = "Open sesame" };
        const string todo = "Say \"Open sesame\" to the door.";

        Assert.False(Single(Facts(23, todo: todo, texts: texts)).Known);
        Assert.Equal("TEXT_Q_SAY_001",
            Single(Facts(23, todo: todo, texts: texts, functions: [["ACTOR0", "TEXT_Q_SAY_001"]])).SayKey);
    }
}
