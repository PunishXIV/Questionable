using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Questionable.Model.Questing;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Questionable.QuestPathGenerator.RoslynShortcuts;

namespace Questionable.QuestPathGenerator.RoslynElements;

internal static class ElementIdExtensions
{
    public static ExpressionSyntax ToExpressionSyntax(this QuestId questId) => ObjectCreationExpression(
            IdentifierName(nameof(QuestId)))
        .WithArgumentList(
            ArgumentList(
                SingletonSeparatedList(
                    Argument(LiteralValue(questId.Value)))));

    public static ExpressionSyntax ToExpressionSyntax(this AlliedSocietyDailyId alliedSocietyDailyId) => ObjectCreationExpression(
            IdentifierName(nameof(AlliedSocietyDailyId)))
        .WithArgumentList(
            ArgumentList(
                SeparatedList<ArgumentSyntax>(
                    new SyntaxNodeOrToken[]
                    {
                        Argument(LiteralValue(alliedSocietyDailyId.AlliedSociety)),
                        Token(SyntaxKind.CommaToken),
                        Argument(LiteralValue(alliedSocietyDailyId.Rank)),
                    })));

    public static ExpressionSyntax ToExpressionSyntax(this UnlockLinkId unlockLinkId) => ObjectCreationExpression(
            IdentifierName(nameof(UnlockLinkId)))
        .WithArgumentList(
            ArgumentList(
                SingletonSeparatedList(
                    Argument(LiteralValue(unlockLinkId.Value)))));

    public static ExpressionSyntax ToExpressionSyntax(this AetherCurrentId aetherCurrentId) => ObjectCreationExpression(
            IdentifierName(nameof(AetherCurrentId)))
        .WithArgumentList(
            ArgumentList(
                SingletonSeparatedList(
                    Argument(LiteralValue(aetherCurrentId.Value)))));
}
