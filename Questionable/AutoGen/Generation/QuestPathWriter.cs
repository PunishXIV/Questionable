// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Deckerz

using System.Text.Json;
using System.Text.Json.Nodes;
using Questionable.Utils;

namespace Questionable.AutoGen.Generation;

internal static class QuestPathWriter
{
    internal static string Serialize(QuestPathResult result)
    {
        JsonObject output = (JsonObject)JsonSerializer.SerializeToNode(result.Root, JsonOptions.Default)!;
        InjectDevComments(output, result);
        return QuestPathJson.Write(output, JsonOptions.Default);
    }

    internal static FileInfo Write(QuestPathResult result, string path)
    {
        FileInfo file = new(path);
        file.Directory?.Create();
        File.WriteAllText(file.FullName, Serialize(result) + Environment.NewLine);
        return file;
    }

    private static void InjectDevComments(JsonObject output, QuestPathResult result)
    {
        if (output["QuestSequence"] is not JsonArray sequences)
            return;

        for (int i = 0; i < sequences.Count && i < result.Root.QuestSequence.Count; i++)
        {
            if (sequences[i] is not JsonObject sequenceNode)
                continue;

            QuestSequence sequence = result.Root.QuestSequence[i];
            if (sequenceNode["Steps"] is not JsonArray steps)
                continue;

            for (int j = 0; j < steps.Count && j < sequence.Steps.Count; j++)
            {
                if (steps[j] is JsonObject stepNode && result.Provenance.TryGetValue(sequence.Steps[j], out string? note))
                    stepNode["$"] = note;
            }
        }
    }
}
