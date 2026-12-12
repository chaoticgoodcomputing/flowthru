using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1417: move every capability opt-in that follows
/// <c>.Bind(…)</c> in a declaration chain to just before it, keeping their
/// order. One fix rewrites the whole chain, and Fix All rewrites each chain
/// once, so <c>dotnet format analyzers --diagnostics FT1417</c> migrates a
/// solution in one pass.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1417MoveOptInBeforeBindFix)), Shared]
public sealed class Ft1417MoveOptInBeforeBindFix : CodeFixProvider
{
  private const string Title = "Move the opt-in before .Bind(…)";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.OptInAfterBind.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() =>
    FixAllProvider.Create(
      async (fixAllContext, document, diagnostics) =>
      {
        var root = await document
          .GetSyntaxRootAsync(fixAllContext.CancellationToken)
          .ConfigureAwait(false);
        if (root is null)
          return null;
        var chains = diagnostics
          .Select(d => ChainAt(root, d))
          .OfType<ExpressionSyntax>()
          .Distinct()
          .ToList();
        return Rewrite(document, root, chains);
      }
    );

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (
      root is null
      || diagnostic.Properties.ContainsKey(OptInAfterBindAnalyzer.BindInHelperProperty)
      || ChainAt(root, diagnostic) is not { } chain
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: Title,
        createChangedDocument: _ => Task.FromResult(Rewrite(context.Document, root, [chain])),
        equivalenceKey: nameof(Ft1417MoveOptInBeforeBindFix)
      ),
      context.Diagnostics
    );
  }

  /// <summary>The whole chain the reported opt-in belongs to.</summary>
  private static ExpressionSyntax? ChainAt(SyntaxNode root, Diagnostic diagnostic)
  {
    if (
      root.FindToken(diagnostic.Location.SourceSpan.Start).Parent?.Parent
      is not MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax call }
    )
      return null;
    ExpressionSyntax node = call;
    while (
      node.Parent is MemberAccessExpressionSyntax access
      && access.Expression == node
      && access.Parent is InvocationExpressionSyntax outer
      && outer.Expression == access
    )
      node = outer;
    return node;
  }

  private static Document Rewrite(
    Document document,
    SyntaxNode root,
    IReadOnlyCollection<ExpressionSyntax> chains
  ) =>
    document.WithSyntaxRoot(
      root.ReplaceNodes(chains, (original, _) => Reorder(original) ?? original)
    );

  /// <summary>
  /// <paramref name="chain"/> with every opt-in after its <c>.Bind(…)</c>
  /// moved to just before it, or <c>null</c> when there is nothing to move.
  /// </summary>
  private static ExpressionSyntax? Reorder(ExpressionSyntax chain)
  {
    var calls = new List<(MemberAccessExpressionSyntax Access, ArgumentListSyntax Arguments)>();
    ExpressionSyntax start = chain;
    while (
      start is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
    )
    {
      calls.Insert(0, (access, call.ArgumentList));
      start = access.Expression;
      if (access.Name.Identifier.Text == "Of" && OptInAfterBindAnalyzer.IsItem(access.Expression))
        break;
    }

    var bind = calls.FindIndex(c => c.Access.Name.Identifier.Text == "Bind");
    if (bind < 0)
      return null;
    var moved = calls
      .Skip(bind + 1)
      .Where(c => OptInAfterBindAnalyzer.IsOptIn(c.Access.Name.Identifier.Text))
      .ToList();
    if (moved.Count == 0)
      return null;

    var order = calls
      .Take(bind)
      .Concat(moved)
      .Concat(calls.Skip(bind).Where(c => !moved.Contains(c)))
      .ToList();

    // Layout belongs to the position, not the call: the call now at a
    // position takes the line break and indent the call there had.
    var rebuilt = start;
    for (var i = 0; i < order.Count; i++)
    {
      var (access, arguments) = order[i];
      var dot = access.OperatorToken.WithLeadingTrivia(calls[i].Access.OperatorToken.LeadingTrivia);
      var close = arguments.CloseParenToken.WithTrailingTrivia(
        calls[i].Arguments.CloseParenToken.TrailingTrivia
      );
      rebuilt = SyntaxFactory.InvocationExpression(
        access.WithOperatorToken(dot).WithExpression(rebuilt),
        arguments.WithCloseParenToken(close)
      );
    }
    return rebuilt.WithTrailingTrivia(chain.GetTrailingTrivia());
  }
}
