using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1005: an item schema property's <c>set</c> accessor becomes
/// <c>init</c>, keeping its modifiers (<c>private set</c> → <c>private init</c>).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1005UseInitFix)), Shared]
public sealed class Ft1005UseInitFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(SchemaGeneratorDiagnostics.MutableSchema.Id);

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
    if (
      root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
        .AncestorsAndSelf()
        .OfType<AccessorDeclarationSyntax>()
        .FirstOrDefault()
        is not { } setter
      || !setter.IsKind(SyntaxKind.SetAccessorDeclaration)
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Use init",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(
                setter,
                SyntaxFactory.AccessorDeclaration(
                  SyntaxKind.InitAccessorDeclaration,
                  setter.AttributeLists,
                  setter.Modifiers,
                  SyntaxFactory.Token(SyntaxKind.InitKeyword).WithTriviaFrom(setter.Keyword),
                  setter.Body,
                  setter.ExpressionBody,
                  setter.SemicolonToken
                )
              )
            )
          ),
        equivalenceKey: nameof(Ft1005UseInitFix)
      ),
      diagnostic
    );
  }
}
