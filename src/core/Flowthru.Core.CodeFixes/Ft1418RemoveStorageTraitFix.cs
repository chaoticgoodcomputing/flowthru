using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Storage;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1418: delete an assignment to a removed
/// <c>StorageTraits</c> member. An initializer left empty goes too
/// (<c>new() { CanStream = true }</c> becomes <c>new()</c>, and
/// <c>traits with { IsPersistent = false }</c> becomes <c>traits</c>). Fix
/// All rewrites each initializer once, so
/// <c>dotnet format analyzers --diagnostics FT1418</c> migrates a solution in
/// one pass.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1418RemoveStorageTraitFix)), Shared]
public sealed class Ft1418RemoveStorageTraitFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(StorageDiagnostics.StorageTraitRemoved.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() =>
    FixAllProvider.Create(
      async (fixAllContext, document, diagnostics) =>
      {
        var root = await document
          .GetSyntaxRootAsync(fixAllContext.CancellationToken)
          .ConfigureAwait(false);
        return root is null
          ? null
          : Remove(document, root, diagnostics.Select(d => AssignmentAt(root, d)));
      }
    );

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (root is null || AssignmentAt(root, diagnostic) is not { } assignment)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: $"Delete the {((IdentifierNameSyntax)assignment.Left).Identifier.ValueText} assignment",
        createChangedDocument: _ => Task.FromResult(Remove(context.Document, root, [assignment])),
        equivalenceKey: nameof(Ft1418RemoveStorageTraitFix)
      ),
      diagnostic
    );
  }

  private static AssignmentExpressionSyntax? AssignmentAt(SyntaxNode root, Diagnostic diagnostic) =>
    root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
    as AssignmentExpressionSyntax;

  private static Document Remove(
    Document document,
    SyntaxNode root,
    IEnumerable<AssignmentExpressionSyntax?> assignments
  )
  {
    var byOwner = assignments
      .OfType<AssignmentExpressionSyntax>()
      .Where(a => a.Parent is InitializerExpressionSyntax { Parent: not null })
      .GroupBy(a => a.Parent!.Parent!)
      .ToDictionary(g => g.Key, g => g.ToList());
    return document.WithSyntaxRoot(
      root.ReplaceNodes(byOwner.Keys, (original, _) => Without(original, byOwner[original]))
    );
  }

  /// <summary><paramref name="owner"/> without <paramref name="removed"/> in its initializer.</summary>
  private static SyntaxNode Without(SyntaxNode owner, List<AssignmentExpressionSyntax> removed)
  {
    var initializer = owner switch
    {
      BaseObjectCreationExpressionSyntax creation => creation.Initializer,
      WithExpressionSyntax with => with.Initializer,
      _ => null,
    };
    if (initializer is null)
      return owner;

    var all = initializer.Expressions;
    var kept = Enumerable.Range(0, all.Count).Where(i => !removed.Contains(all[i])).ToList();
    if (kept.Count > 0)
    {
      // Each kept member keeps its own separator; the ends keep the trivia
      // the list's ends had, so "{ A, B }" without B is "{ A }".
      var members = kept.Select(i => all[i]).ToList();
      members[0] = members[0].WithLeadingTrivia(all[0].GetLeadingTrivia());
      members[members.Count - 1] = members[members.Count - 1]
        .WithTrailingTrivia(all[all.Count - 1].GetTrailingTrivia());
      var separators = kept.Take(kept.Count - 1)
        .Select(i =>
          i < all.SeparatorCount
            ? all.GetSeparator(i)
            : SyntaxFactory.Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space)
        )
        .ToList();
      // A trailing comma stays a trailing comma.
      if (all.SeparatorCount == all.Count)
        separators.Add(all.GetSeparator(all.Count - 1));
      var rewritten = initializer.WithExpressions(SyntaxFactory.SeparatedList(members, separators));
      return owner switch
      {
        BaseObjectCreationExpressionSyntax creation => creation.WithInitializer(rewritten),
        WithExpressionSyntax with => with.WithInitializer(rewritten),
        _ => owner,
      };
    }

    return owner switch
    {
      ObjectCreationExpressionSyntax creation => creation
        .WithInitializer(null)
        .WithArgumentList(creation.ArgumentList ?? SyntaxFactory.ArgumentList())
        .WithTrailingTrivia(owner.GetTrailingTrivia()),
      ImplicitObjectCreationExpressionSyntax creation => creation
        .WithInitializer(null)
        .WithArgumentList(
          creation.ArgumentList.WithCloseParenToken(
            creation.ArgumentList.CloseParenToken.WithTrailingTrivia(owner.GetTrailingTrivia())
          )
        ),
      WithExpressionSyntax with => with.Expression.WithTrailingTrivia(owner.GetTrailingTrivia()),
      _ => owner,
    };
  }
}
