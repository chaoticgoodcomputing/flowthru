using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Editing;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1413: mark an unsealed environment case <c>sealed</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1413SealCaseFix)), Shared]
public sealed class Ft1413SealCaseFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.UnsealedEnvironmentCase.Id);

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
      root?.FindToken(diagnostic.Location.SourceSpan.Start).Parent is not TypeDeclarationSyntax type
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Make the case sealed",
        createChangedDocument: async ct =>
        {
          var editor = await DocumentEditor.CreateAsync(context.Document, ct).ConfigureAwait(false);
          editor.SetModifiers(type, editor.Generator.GetModifiers(type).WithIsSealed(true));
          return editor.GetChangedDocument();
        },
        equivalenceKey: nameof(Ft1413SealCaseFix)
      ),
      diagnostic
    );
  }
}
