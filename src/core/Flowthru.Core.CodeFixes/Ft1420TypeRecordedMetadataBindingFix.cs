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
/// Code fix for FT1420: rewrite a <c>BindRecordedMetadata</c> override's
/// return type from <c>IBinding&lt;RecordedMetadata&gt;?</c> to
/// <c>IBinding&lt;RecordedMetadata, object, IPersistentMedium&gt;?</c>,
/// qualified the way the original names <c>IBinding</c>. A binding that
/// persists then compiles as it was; a memory binding is a compile error that
/// asks for a persistent store.
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1420TypeRecordedMetadataBindingFix)),
  Shared
]
public sealed class Ft1420TypeRecordedMetadataBindingFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.RecordedMetadataBindingUntyped.Id);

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
      root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
        is not TypeSyntax returnType
      || Typed(returnType) is not { } typed
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Return a binding that persists",
        createChangedDocument: _ =>
          Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(returnType, typed))),
        equivalenceKey: nameof(Ft1420TypeRecordedMetadataBindingFix)
      ),
      diagnostic
    );
  }

  /// <summary>
  /// <paramref name="returnType"/> with <c>object</c> and
  /// <c>IPersistentMedium</c> added to its <c>IBinding</c>'s type arguments;
  /// <c>null</c> when it isn't a one-argument <c>IBinding</c>.
  /// </summary>
  private static TypeSyntax? Typed(TypeSyntax returnType)
  {
    var nullable = returnType as NullableTypeSyntax;
    var inner = nullable?.ElementType ?? returnType;
    var (qualifier, generic) = inner switch
    {
      GenericNameSyntax g => ((NameSyntax?)null, g),
      QualifiedNameSyntax { Right: GenericNameSyntax g } q => (q.Left, g),
      AliasQualifiedNameSyntax { Name: GenericNameSyntax g } a => (a.Alias, g),
      _ => (null, null),
    };
    if (
      generic is null
      || generic.Identifier.Text != "IBinding"
      || generic.TypeArgumentList.Arguments.Count != 1
    )
      return null;

    TypeSyntax medium = SyntaxFactory.IdentifierName("IPersistentMedium");
    if (qualifier is not null)
      medium =
        inner is AliasQualifiedNameSyntax
          ? SyntaxFactory.AliasQualifiedName(
            (IdentifierNameSyntax)qualifier,
            (SimpleNameSyntax)medium
          )
          : SyntaxFactory.QualifiedName(qualifier, (SimpleNameSyntax)medium);
    var arguments = generic.TypeArgumentList.Arguments.AddRange(
      new TypeSyntax[]
      {
        SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.ObjectKeyword)),
        medium,
      }
    );
    var rewritten = (TypeSyntax)
      inner.ReplaceNode(
        generic,
        generic.WithTypeArgumentList(generic.TypeArgumentList.WithArguments(arguments))
      );
    return (nullable is null ? rewritten : nullable.WithElementType(rewritten))
      .NormalizeWhitespace()
      .WithTriviaFrom(returnType);
  }
}
