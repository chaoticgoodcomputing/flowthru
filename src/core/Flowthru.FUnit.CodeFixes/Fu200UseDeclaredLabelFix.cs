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
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU200: replaces an unknown check label with the declared
/// label the analyzer suggests, either the closest one (a typo) or the one
/// check no test names any more (a reworded label). Every label argument in
/// the test class written as the same unknown literal is updated with it, and a
/// label held in a constant is fixed in the constant, so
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

    // A label held in a constant declared here is fixed in the constant, so
    // every use of it follows; otherwise the argument itself is replaced.
    var targets = new List<ExpressionSyntax>
    {
      ConstantInitializer(argument, model, root, ct) ?? argument,
    };
    if (
      model.GetConstantValue(argument, ct) is { HasValue: true, Value: string unknown }
      && argument.FirstAncestorOrSelf<ClassDeclarationSyntax>() is { } testClass
    )
    {
      // Every other label argument in the class written as that literal. A
      // constant reference elsewhere gets its own FU200 and fix.
      targets.AddRange(
        testClass
          .DescendantNodes()
          .Select(n =>
            n switch
            {
              ArgumentSyntax a when IsLabel(a, model, ct) => a.Expression,
              AttributeArgumentSyntax a when IsLabel(a, model, ct) => a.Expression,
              _ => null,
            }
          )
          .OfType<LiteralExpressionSyntax>()
          .Where(e => e != argument && e.Token.ValueText == unknown)
      );
    }

    var replacement = SyntaxFactory.LiteralExpression(
      SyntaxKind.StringLiteralExpression,
      SyntaxFactory.Literal(label)
    );
    return document.WithSyntaxRoot(
      root.ReplaceNodes(targets.Distinct(), (original, _) => replacement.WithTriviaFrom(original))
    );
  }

  /// <summary>
  /// The literal initializer of the source constant <paramref name="argument"/>
  /// names, when it names one declared in this document; otherwise <c>null</c>.
  /// </summary>
  private static ExpressionSyntax? ConstantInitializer(
    ExpressionSyntax argument,
    SemanticModel model,
    SyntaxNode root,
    CancellationToken ct
  ) =>
    model.GetSymbolInfo(argument, ct).Symbol is IFieldSymbol { IsConst: true } field
    && field.DeclaringSyntaxReferences.FirstOrDefault() is { } reference
    && reference.SyntaxTree == root.SyntaxTree
    && reference.GetSyntax(ct)
      is VariableDeclaratorSyntax { Initializer.Value: LiteralExpressionSyntax literal }
      ? literal
      : null;

  private static bool IsLabel(ArgumentSyntax argument, SemanticModel model, CancellationToken ct) =>
    argument.NameColon?.Name.Identifier.ValueText == "label"
    || model.GetOperation(argument, ct) is IArgumentOperation { Parameter.Name: "label" };

  private static bool IsLabel(
    AttributeArgumentSyntax argument,
    SemanticModel model,
    CancellationToken ct
  )
  {
    if (argument.NameEquals is not null)
      return false;
    if (argument.NameColon is { } name)
      return name.Name.Identifier.ValueText == "label";
    // Positional: the attribute constructor's parameter at its position.
    if (
      argument.Parent is not AttributeArgumentListSyntax { Parent: AttributeSyntax attribute } list
      || model.GetSymbolInfo(attribute, ct).Symbol is not IMethodSymbol constructor
    )
      return false;
    var position = list.Arguments.IndexOf(argument);
    return position < constructor.Parameters.Length
      && constructor.Parameters[position].Name == "label";
  }
}
