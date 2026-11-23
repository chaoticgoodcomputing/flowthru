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
/// Code fix for FT1405: name the positional label argument,
/// <c>"ids should be unique"</c> → <c>label: "ids should be unique"</c>. The
/// argument keeps its position, which C# allows for a named argument in place.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1405NameTheLabelFix)), Shared]
public sealed class Ft1405NameTheLabelFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.CheckLabelNotNamed.Id);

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
      is not { NameColon: null } argument
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Name the argument label:",
        createChangedDocument: _ =>
        {
          var named = argument
            .WithNameColon(
              SyntaxFactory
                .NameColon(CheckLabelNamedAnalyzer.LabelParameterName)
                .WithTrailingTrivia(SyntaxFactory.Space)
            )
            .WithLeadingTrivia(argument.GetLeadingTrivia())
            .WithExpression(argument.Expression.WithoutLeadingTrivia());
          return Task.FromResult(
            context.Document.WithSyntaxRoot(root.ReplaceNode(argument, named))
          );
        },
        equivalenceKey: nameof(Ft1405NameTheLabelFix)
      ),
      diagnostic
    );
  }
}
