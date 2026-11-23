using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.FUnit.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU200: replaces an unknown check label with the declared
/// label the analyzer suggests, either the closest one (a typo) or the one
/// check no test names any more (a reworded label). Every argument in the
/// test class that names the same unknown label is updated with it, so
/// rewording a check is one fix.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu200UseDeclaredLabelFix)), Shared]
public sealed class Fu200UseDeclaredLabelFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU200");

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

    foreach (var diagnostic in context.Diagnostics)
    {
      if (
        !diagnostic.Properties.TryGetValue(ItemTestAnalyzer.SuggestionProperty, out var label)
        || label is null
      )
        continue;
      if (
        root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
        is not ExpressionSyntax argument
      )
        continue;

      context.RegisterCodeFix(
        CodeAction.Create(
          title: $"Use \"{label}\"",
          createChangedDocument: ct => UseLabelAsync(context.Document, argument, label, ct),
          equivalenceKey: $"{nameof(Fu200UseDeclaredLabelFix)}:{label}"
        ),
        diagnostic
      );
    }
  }

  private static async Task<Document> UseLabelAsync(
    Document document,
    ExpressionSyntax argument,
    string label,
    CancellationToken ct
  )
  {
    var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
    var model = await document.GetSemanticModelAsync(ct).ConfigureAwait(false);
    if (root is null || model is null)
      return document;

    var targets = new List<ExpressionSyntax> { argument };
    if (
      model.GetConstantValue(argument, ct) is { HasValue: true, Value: string unknown }
      && argument.FirstAncestorOrSelf<ClassDeclarationSyntax>() is { } testClass
    )
    {
      targets = testClass
        .DescendantNodes()
        .Select(n =>
          n switch
          {
            ArgumentSyntax a => a.Expression,
            AttributeArgumentSyntax a => a.Expression,
            _ => null,
          }
        )
        .Where(e =>
          e is not null
          && model.GetConstantValue(e, ct) is { HasValue: true, Value: string value }
          && value == unknown
        )
        .Select(e => e!)
        .ToList();
    }

    var replacement = SyntaxFactory.LiteralExpression(
      SyntaxKind.StringLiteralExpression,
      SyntaxFactory.Literal(label)
    );
    return document.WithSyntaxRoot(
      root.ReplaceNodes(targets, (original, _) => replacement.WithTriviaFrom(original))
    );
  }
}
