// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Questionable.External;

internal static unsafe class YesNoWindow
{
    public static AtkUnitBase* From(AgentId agent) =>
        Find(asker => asker.AgentInterface == AgentModule.Instance()->GetAgentByInternalId(agent));

    // A party invite is the same window; only what an NPC asks is opened by no agent (IDA 0x1417A63E0).
    public static AtkUnitBase* FromNpc() => Find(asker => !AgentModule.Instance()->Agents.Contains(asker.AgentInterface));

    // The game stores who asked after the window has opened, so this finds nothing during PostSetup.
    private static AtkUnitBase* Find(Predicate<AtkModule.AddonCallbackEntry> isAsker)
    {
        AtkUnitBase* window;
        for (var index = 1; (window = RaptureAtkUnitManager.Instance()->GetAddonByName("SelectYesno", index)) != null; index++)
        {
            if (GenericHelpers.IsAddonReady(window)
                && RaptureAtkModule.Instance()->AddonCallbackMapping.TryGetValue(window->Id, out var asker, false)
                && isAsker(asker))
            {
                return window;
            }
        }

        return null;
    }
}
