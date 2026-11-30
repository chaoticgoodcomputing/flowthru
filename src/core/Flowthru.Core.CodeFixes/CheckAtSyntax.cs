using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Rewrites a check's <c>at:</c> argument to a set of <c>CheckAt</c> flags,
/// for the timing code fixes (FT1402–FT1404, FT1407–FT1409).
/// </summary>
internal static class CheckAtSyntax
{
  // CheckAt's flag values (Flowthru.Data.Quality.CheckAt), in declaration order.
  private static readonly (int Flag, string Name)[] Flags =
  [
    (1, "PreFlightSample"),
    (2, "PreFlightFull"),
    (4, "BeforeWrite"),
    (8, "AfterWrite"),
    (16, "BeforeRead"),
    (32, "OnDemand"),
  ];

  /// <summary>
  /// <paramref name="root"/> with <paramref name="argument"/> holding
  /// <paramref name="keep"/>. With nothing to keep, the argument goes (the
  /// call falls back to its <c>Auto</c> default), or becomes
  /// <c>CheckAt.Auto</c> when <paramref name="required"/>.
  /// </summary>
  public static SyntaxNode Narrow(SyntaxNode root, ArgumentSyntax argument, int keep, bool required)
  {
    if (keep == 0 && !required && argument.Parent is ArgumentListSyntax list)
      return root.ReplaceNode(list, list.WithArguments(list.Arguments.Remove(argument)));
    var qualifier = Qualifier(argument.Expression);
    var value =
      keep == 0
        ? SyntaxFactory.MemberAccessExpression(
          SyntaxKind.SimpleMemberAccessExpression,
          qualifier,
          SyntaxFactory.IdentifierName("Auto")
        )
        : Timings(keep, qualifier);
    var replaced = argument.WithExpression(value.WithTriviaFrom(argument.Expression));
    if (argument.NameColon is null)
      replaced = replaced.WithNameColon(
        SyntaxFactory.NameColon("at").WithTrailingTrivia(SyntaxFactory.Space)
      );
    return root.ReplaceNode(argument, replaced);
  }

  /// <summary>How the original <c>at:</c> spelled the enum (<c>CheckAt</c> or a qualified name).</summary>
  public static ExpressionSyntax Qualifier(ExpressionSyntax original) =>
    original
      .DescendantNodesAndSelf()
      .OfType<MemberAccessExpressionSyntax>()
      .FirstOrDefault(m =>
        Flags.Any(f => f.Name == m.Name.Identifier.ValueText)
        || m.Name.Identifier.ValueText is "Promise" or "Auto"
      )
      ?.Expression.WithoutTrivia() ?? SyntaxFactory.IdentifierName("CheckAt");

  /// <summary><paramref name="flags"/> as <c>CheckAt.A | CheckAt.B</c>.</summary>
  public static ExpressionSyntax Timings(int flags, ExpressionSyntax qualifier)
  {
    var members = new List<ExpressionSyntax>();
    foreach (var (flag, name) in Flags)
    {
      if ((flags & flag) != 0)
        members.Add(
          SyntaxFactory.MemberAccessExpression(
            SyntaxKind.SimpleMemberAccessExpression,
            qualifier,
            SyntaxFactory.IdentifierName(name)
          )
        );
    }
    return members
      .Skip(1)
      .Aggregate(
        members[0],
        (left, right) =>
          SyntaxFactory.BinaryExpression(
            SyntaxKind.BitwiseOrExpression,
            left.WithTrailingTrivia(SyntaxFactory.Space),
            SyntaxFactory.Token(SyntaxKind.BarToken).WithTrailingTrivia(SyntaxFactory.Space),
            right
          )
      );
  }
}
