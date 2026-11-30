using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1407. A built-in asking for timings it can't run at keeps
/// only the ones it can (<c>at: CheckAt.BeforeRead | CheckAt.OnDemand</c> →
/// <c>at: CheckAt.OnDemand</c>), or drops <c>at:</c> when none are left. A
/// <c>.CheckWriteTarget()</c> on an item constrained <c>CanWrite = false</c>
/// is removed from the chain.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1407FixBuiltinTimingFix)), Shared]
public sealed class Ft1407FixBuiltinTimingFix : CodeFixProvider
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

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.BuiltinCheckTiming.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    if (root is null)
      return;

    var diagnostic = context.Diagnostics.First();
    var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
    diagnostic.Properties.TryGetValue("Fix", out var fix);

    if (fix == "Remove")
    {
      if (
        node.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault()
        is not { Expression: MemberAccessExpressionSyntax access } call
      )
        return;
      context.RegisterCodeFix(
        CodeAction.Create(
          title: "Remove .CheckWriteTarget()",
          createChangedDocument: _ =>
            Task.FromResult(
              context.Document.WithSyntaxRoot(
                root.ReplaceNode(call, access.Expression.WithTriviaFrom(call))
              )
            ),
          equivalenceKey: nameof(Ft1407FixBuiltinTimingFix) + ".Remove"
        ),
        diagnostic
      );
      return;
    }

    if (
      fix != "Narrow"
      || !diagnostic.Properties.TryGetValue("Keep", out var keepText)
      || !int.TryParse(keepText, out var keep)
      || node.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault()
        is not { Parent: ArgumentListSyntax list } argument
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: keep == 0
          ? "Remove at: (run at the derived timings)"
          : "Keep only the timings it can run at",
        createChangedDocument: _ =>
        {
          var changed =
            keep == 0
              ? root.ReplaceNode(list, list.WithArguments(list.Arguments.Remove(argument)))
              : root.ReplaceNode(
                argument,
                argument.WithExpression(
                  Timings(keep, Qualifier(argument.Expression)).WithTriviaFrom(argument.Expression)
                )
              );
          return Task.FromResult(context.Document.WithSyntaxRoot(changed));
        },
        equivalenceKey: nameof(Ft1407FixBuiltinTimingFix) + ".Narrow"
      ),
      diagnostic
    );
  }

  /// <summary>How the original <c>at:</c> spelled the enum (<c>CheckAt</c> or a qualified name).</summary>
  private static ExpressionSyntax Qualifier(ExpressionSyntax original) =>
    original
      .DescendantNodesAndSelf()
      .OfType<MemberAccessExpressionSyntax>()
      .FirstOrDefault(m =>
        Flags.Any(f => f.Name == m.Name.Identifier.ValueText)
        || m.Name.Identifier.ValueText == "Promise"
      )
      ?.Expression.WithoutTrivia() ?? SyntaxFactory.IdentifierName("CheckAt");

  /// <summary><paramref name="flags"/> as <c>CheckAt.A | CheckAt.B</c>.</summary>
  private static ExpressionSyntax Timings(int flags, ExpressionSyntax qualifier)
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
