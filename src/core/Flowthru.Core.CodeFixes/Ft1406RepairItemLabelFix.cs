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
/// Code fix for FT1406: rewrite a literal item label into a configuration key
/// segment, <c>"Raw:Companies"</c> → <c>"Raw.Companies"</c> (section
/// separators become '.', surrounding whitespace goes). A label built from
/// constants, or one with nothing valid left, gets no fix.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1406RepairItemLabelFix)), Shared]
public sealed class Ft1406RepairItemLabelFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.ItemLabelNotConfigurationKey.Id);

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
        .OfType<ArgumentSyntax>()
        .FirstOrDefault()
        ?.Expression
        is not LiteralExpressionSyntax literal
      || !literal.IsKind(SyntaxKind.StringLiteralExpression)
      || ItemLabelConfigurationKeyAnalyzer.Repair(literal.Token.ValueText) is not { } repaired
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: $"Use the label \"{repaired}\"",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(
                literal,
                SyntaxFactory
                  .LiteralExpression(
                    SyntaxKind.StringLiteralExpression,
                    SyntaxFactory.Literal(repaired)
                  )
                  .WithTriviaFrom(literal)
              )
            )
          ),
        equivalenceKey: nameof(Ft1406RepairItemLabelFix)
      ),
      diagnostic
    );
  }
}
