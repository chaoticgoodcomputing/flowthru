using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Schema.Column;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1006: removes the <c>Definition = …</c> argument from one
/// of the <c>[FlowthruColumn]</c> declarations that disagree, so the NewType
/// keeps the other's definition.
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1006RemoveConflictingDefinitionFix)),
  Shared
]
public sealed class Ft1006RemoveConflictingDefinitionFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(ColumnGeneratorDiagnostics.ConflictingDefinition.Id);

  // Fixing every site would remove every definition; fix one site at a time.
  /// <inheritdoc/>
  public override FixAllProvider? GetFixAllProvider() => null;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (
      root?.FindNode(diagnostic.Location.SourceSpan) is not { } node
      || node.AncestorsAndSelf().OfType<AttributeArgumentSyntax>().FirstOrDefault()
        is not { } argument
      || argument.Parent is not AttributeArgumentListSyntax arguments
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Remove this Definition (keep the other declaration's)",
        createChangedDocument: _ =>
          Task.FromResult(
            context.Document.WithSyntaxRoot(
              root.ReplaceNode(
                arguments,
                arguments.WithArguments(arguments.Arguments.Remove(argument))
              )
            )
          ),
        equivalenceKey: nameof(Ft1006RemoveConflictingDefinitionFix)
      ),
      diagnostic
    );
  }
}
