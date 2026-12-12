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
/// Code fix for FU205: removes an outcome attribute (<c>[Fails]</c>,
/// <c>[Passes]</c>, <c>[Skips]</c>) or <c>[FailsToLoad]</c> that an inline
/// <c>[FUnitItemTest]</c> ignores; the test asserts on the report it
/// evaluates instead.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu205RemoveIgnoredOutcomeFix)), Shared]
public sealed class Fu205RemoveIgnoredOutcomeFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU205");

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
        title: "Remove the ignored outcome attribute",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(method, AttributeEdits.Remove(method, attribute))
            )
          ),
        equivalenceKey: nameof(Fu205RemoveIgnoredOutcomeFix)
      ),
      diagnostic
    );
  }
}
