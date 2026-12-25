using Questionable.Controller.Steps;
using Questionable.Controller.Steps.Interactions;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class TaskCreatorTests
{
    [Fact]
    public void InsideOwnBattle_EnteredEarly()
    {
        ITask[] waiting = [new QuestBattle.Start(362), new QuestBattle.EnableAi(362)];

        Assert.True(TaskCreator.EnteredEarly(waiting, x => x == 362));
        Assert.False(TaskCreator.EnteredEarly(waiting, x => x == 1));
        Assert.False(TaskCreator.EnteredEarly([new QuestBattle.EnableAi(362)], _ => true));
    }
}
