using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Questionable.External;
using Xunit;

namespace Questionable.Tests.Steps;

public sealed class StylistIpcTests
{
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, true)]
    public void QuestItemWorn_ForcesEquip(bool equip, bool? sent)
    {
        NoPluginsInstalled.Ensure();
        using var ipc = new StylistIpc(NullLogger<StylistIpc>.Instance);
        List<(bool? MoveItems, bool? Equip)> requests = [];
        typeof(StylistIpc).GetField("_updateGearset", BindingFlags.NonPublic | BindingFlags.Instance)!
            .SetValue(ipc, new Action<bool?, bool?>((move, equip) => requests.Add((move, equip))));

        Assert.True(ipc.UpdateGearset(equip));
        Assert.True(ipc.UpdateGearset(equip));

        Assert.Equal(2, requests.Count);
        Assert.All(requests, request => Assert.Equal((true, sent), request));
    }
}
