namespace Questionable.Controller.Steps.Common;

internal static class NpcVisit
{
    internal static void Talk(uint npcId, GameFunctions gameFunctions, ICondition condition, ref DateTime nextTry)
    {
        // TextAdvance moves the NPC's talk along.
        if (condition[ConditionFlag.OccupiedInEvent] || condition[ConditionFlag.OccupiedInQuestEvent])
            return;

        if (condition[ConditionFlag.Mounted])
        {
            gameFunctions.Unmount();
            return;
        }

        if (gameFunctions.FindObjectByDataId(npcId) is { } npc)
        {
            gameFunctions.InteractWith(npc);
            nextTry = DateTime.Now.AddSeconds(2);
        }
    }
}
