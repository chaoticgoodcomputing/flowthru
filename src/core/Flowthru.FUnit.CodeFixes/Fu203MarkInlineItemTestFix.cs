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
/// Code fix for FU203: marks a method of an item-test class
/// <c>[FUnitItemTest]</c>, so it runs as an inline test.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu203MarkInlineItemTestFix)), Shared]
public sealed class Fu203MarkInlineItemTestFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU203");

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (
      root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent
      is not MethodDeclarationSyntax method
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Mark [FUnitItemTest]",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(method, AttributeEdits.AddFirst(method, "FUnitItemTest"))
            )
          ),
        equivalenceKey: nameof(Fu203MarkInlineItemTestFix)
      ),
      diagnostic
    );
  }
}
