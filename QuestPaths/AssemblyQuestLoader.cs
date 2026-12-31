using System.IO;

namespace Questionable.QuestPaths;

public static class AssemblyQuestLoader
{
    public static Stream QuestSchemaStream =>
        typeof(AssemblyQuestLoader).Assembly.GetManifestResourceStream("Questionable.QuestPaths.QuestSchema")!;
}
