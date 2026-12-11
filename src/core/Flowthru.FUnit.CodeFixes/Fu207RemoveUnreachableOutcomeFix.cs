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
/// Code fix for FU207: removes a <c>[Fails]</c> or <c>[Passes]</c> naming a
/// declared check from a <c>[FailsToLoad]</c> test. When the fixture doesn't
/// load, that check is skipped, so the outcome could never hold.
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu207RemoveUnreachableOutcomeFix)),
  Shared
]
public sealed class Fu207RemoveUnreachableOutcomeFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU207");

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    var attribute = root
      ?.FindNode(diagnostic.Location.SourceSpan)
      .FirstAncestorOrSelf<AttributeSyntax>();
    if (root is null || attribute?.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { } method)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Remove the outcome that can't hold",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(method, AttributeEdits.Remove(method, attribute))
            )
          ),
        equivalenceKey: nameof(Fu207RemoveUnreachableOutcomeFix)
      ),
      diagnostic
    );
  }
}
