using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Json.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace Questionable.QuestPathGenerator;

public static class Utils
{
    public static IReadOnlyList<AdditionalText> RegisterSchemas(GeneratorExecutionContext context)
    {
        AdditionalText commonAethernetShardFile =
            context.AdditionalFiles.Single(x => string.Equals(Path.GetFileName(x.Path), "common-aethernetshard.json", StringComparison.Ordinal));
        AdditionalText commonAetheryteFile =
            context.AdditionalFiles.Single(x => string.Equals(Path.GetFileName(x.Path), "common-aetheryte.json", StringComparison.Ordinal));
        AdditionalText commonClassJobFile =
            context.AdditionalFiles.Single(x => string.Equals(Path.GetFileName(x.Path), "common-classjob.json", StringComparison.Ordinal));
        AdditionalText commonCompletionFlagsFile =
            context.AdditionalFiles.Single(x => string.Equals(Path.GetFileName(x.Path), "common-completionflags.json", StringComparison.Ordinal));
        AdditionalText commonVector3File = context.AdditionalFiles.Single(x => string.Equals(Path.GetFileName(x.Path), "common-vector3.json", StringComparison.Ordinal));
        AdditionalText? questSchemaFile = context.AdditionalFiles.SingleOrDefault(x => string.Equals(Path.GetFileName(x.Path), "quest-v2.json", StringComparison.Ordinal));

        SchemaRegistry.Global.Register(
            new(
                "https://qstxiv.github.io/schema/common-aethernetshard.json"),
            JsonSchema.FromText(commonAethernetShardFile.GetText(context.CancellationToken)!.ToString()));
        SchemaRegistry.Global.Register(
            new(
                "https://qstxiv.github.io/schema/common-aetheryte.json"),
            JsonSchema.FromText(commonAetheryteFile.GetText(context.CancellationToken)!.ToString()));
        SchemaRegistry.Global.Register(
            new(
                "https://qstxiv.github.io/schema/common-classjob.json"),
            JsonSchema.FromText(commonClassJobFile.GetText(context.CancellationToken)!.ToString()));
        SchemaRegistry.Global.Register(
            new(
                "https://qstxiv.github.io/schema/common-completionflags.json"),
            JsonSchema.FromText(commonCompletionFlagsFile.GetText(context.CancellationToken)!.ToString()));
        SchemaRegistry.Global.Register(
            new("https://qstxiv.github.io/schema/common-vector3-v2.json"),
            JsonSchema.FromText(commonVector3File.GetText(context.CancellationToken)!.ToString()));

        if (questSchemaFile != null)
        {
            SchemaRegistry.Global.Register(
                new("https://qstxiv.github.io/schema/quest-v2.json"),
                JsonSchema.FromText(questSchemaFile.GetText(context.CancellationToken)!.ToString()));
        }

        List<AdditionalText?> jsonSchemaFiles =
        [
            commonAethernetShardFile,
            commonAetheryteFile,
            commonClassJobFile,
            commonCompletionFlagsFile,
            commonVector3File,
            questSchemaFile,
        ];
        return jsonSchemaFiles.Where(x => x != null).Cast<AdditionalText>().ToList();
    }

    public static IEnumerable<(T, JsonNode)> GetAdditionalFiles<T>(GeneratorExecutionContext context,
        IReadOnlyList<AdditionalText> jsonSchemaFiles, JsonSchema jsonSchema, DiagnosticDescriptor invalidJson,
        Func<string, T> idParser)
    {
        foreach (AdditionalText? additionalFile in context.AdditionalFiles)
        {
            if (additionalFile == null || jsonSchemaFiles.Contains(additionalFile))
                continue;

            if (!string.Equals(Path.GetExtension(additionalFile.Path), ".json", StringComparison.Ordinal))
                continue;

            string name = Path.GetFileName(additionalFile.Path);
            if (!name.Contains("_"))
                continue;

            T id = idParser(name.Substring(0, name.IndexOf('_')));

            SourceText? text = additionalFile.GetText(context.CancellationToken);
            if (text == null)
                continue;

            JsonNode? node = JsonNode.Parse(text.ToString());
            if (node == null)
                continue;

            string? schemaLocation = node["$schema"]?.GetValue<string?>();
            if (schemaLocation == null || new Uri(schemaLocation) != jsonSchema.GetId())
                continue;

            EvaluationResults evaluationResult = jsonSchema.Evaluate(node, new()
            {
                Culture = CultureInfo.InvariantCulture,
                OutputFormat = OutputFormat.List,
            });
            if (evaluationResult.HasErrors)
            {
                Diagnostic error = Diagnostic.Create(invalidJson, location: null, Path.GetFileName(additionalFile.Path));
                context.ReportDiagnostic(error);
                continue;
            }

            yield return (id, node);
        }
    }

    public static IReadOnlyList<MethodDeclarationSyntax> CreateMethods<TId, TQuest>(string prefix,
        IReadOnlyList<IGrouping<string, (TId, TQuest)>> partitions,
        Func<List<(TId, TQuest)>, StatementSyntax[]> toInitializers)
    {
        List<MethodDeclarationSyntax> methods =
        [
            MethodDeclaration(
                    PredefinedType(
                        Token(SyntaxKind.VoidKeyword)),
                    Identifier(prefix))
                .WithModifiers(
                    TokenList(
                        Token(SyntaxKind.PrivateKeyword),
                        Token(SyntaxKind.StaticKeyword)))
                .WithBody(
                    Block(
                        partitions
                            .Select(x =>
                                ExpressionStatement(
                                    InvocationExpression(
                                        IdentifierName(x.Key)))))),
        ];

        foreach (IGrouping<string, (TId, TQuest)>? partition in partitions)
        {
            methods.Add(MethodDeclaration(
                    PredefinedType(
                        Token(SyntaxKind.VoidKeyword)),
                    Identifier(partition.Key))
                .WithModifiers(
                    TokenList(
                        Token(SyntaxKind.PrivateKeyword),
                        Token(SyntaxKind.StaticKeyword)))
                .WithBody(
                    Block(toInitializers(partition.ToList()))));
        }

        return methods;
    }
}
