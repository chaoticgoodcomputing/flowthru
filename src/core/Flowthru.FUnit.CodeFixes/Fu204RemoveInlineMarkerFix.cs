using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU204: removes <c>[FUnitItemTest]</c> from a method that
/// names fixtures, so it runs once per fixture instead of ignoring them.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu204RemoveInlineMarkerFix)), Shared]
public sealed class Fu204RemoveInlineMarkerFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU204");

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var model = await context
      .Document.GetSemanticModelAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (
      model is null
      || root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent
        is not MethodDeclarationSyntax method
    )
      return;
    var marker = method
      .AttributeLists.SelectMany(l => l.Attributes)
      .FirstOrDefault(a =>
        model.GetTypeInfo(a, context.CancellationToken).Type?.ToDisplayString()
        == "Flowthru.Step.Testing.FUnitItemTestAttribute"
      );
    if (marker is null)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Remove [FUnitItemTest] to run against the fixtures",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(method, AttributeEdits.Remove(method, marker))
            )
          ),
        equivalenceKey: nameof(Fu204RemoveInlineMarkerFix)
      ),
      diagnostic
    );
  }
}
