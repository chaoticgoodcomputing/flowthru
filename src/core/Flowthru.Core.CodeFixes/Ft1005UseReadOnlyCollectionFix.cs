using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Schema;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1005 on a mutable collection type: <c>List&lt;T&gt;</c> (and
/// the other list-shaped collections) and <c>T[]</c> become
/// <c>IReadOnlyList&lt;T&gt;</c>, and a dictionary becomes
/// <c>IReadOnlyDictionary&lt;TKey, TValue&gt;</c>. A target-typed
/// <c>new()</c> initializer, which an interface can't satisfy, is spelled out
/// with the original type (<c>new List&lt;T&gt;()</c>,
/// <c>new Dictionary&lt;…&gt;()</c>), not <c>[]</c>, whose fixed-size result
/// EF Core owned collections reject on load. Sets get no fix (see FT2010). Arrays aren't offered
/// <c>ImmutableArray&lt;T&gt;</c>: EF Core can't store it, while
/// <c>IReadOnlyList&lt;T&gt;</c> holds in every serializer that holds a
/// collection.
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1005UseReadOnlyCollectionFix)),
  Shared
]
public sealed class Ft1005UseReadOnlyCollectionFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(SchemaGeneratorDiagnostics.MutableSchema.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var diagnostic = context.Diagnostics.First();
    if (
      !diagnostic.Properties.TryGetValue(MutableSchemaAnalyzer.ReplacementProperty, out var kind)
      || kind is null
    )
      return;

    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    if (
      root?.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
      is not TypeSyntax typeSyntax
    )
      return;

    switch (kind)
    {
      case MutableSchemaAnalyzer.ReplacementArray when typeSyntax is ArrayTypeSyntax array:
        Register(context, diagnostic, "IReadOnlyList", array, [array.ElementType]);
        break;
      case MutableSchemaAnalyzer.ReplacementList
        when GenericArguments(typeSyntax) is { Count: 1 } args:
        Register(context, diagnostic, "IReadOnlyList", typeSyntax, args);
        break;
      case MutableSchemaAnalyzer.ReplacementDictionary
        when GenericArguments(typeSyntax) is { Count: 2 } args:
        Register(context, diagnostic, "IReadOnlyDictionary", typeSyntax, args);
        break;
    }
  }

  private static void Register(
    CodeFixContext context,
    Diagnostic diagnostic,
    string replacementName,
    TypeSyntax original,
    SeparatedSyntaxList<TypeSyntax> arguments
  ) =>
    context.RegisterCodeFix(
      CodeAction.Create(
        title: $"Use {replacementName}",
        createChangedDocument: ct =>
          ReplaceAsync(context.Document, original, replacementName, arguments, ct),
        equivalenceKey: $"{nameof(Ft1005UseReadOnlyCollectionFix)}:{replacementName}"
      ),
      diagnostic
    );

  private static async Task<Document> ReplaceAsync(
    Document document,
    TypeSyntax original,
    string replacementName,
    SeparatedSyntaxList<TypeSyntax> arguments,
    CancellationToken cancellationToken
  )
  {
    var root = await document.GetSyntaxRootAsync(cancellationToken).ConfigureAwait(false);
    if (root is null)
      return document;

    var replacement = SyntaxFactory
      .GenericName(SyntaxFactory.Identifier(replacementName))
      .WithTypeArgumentList(SyntaxFactory.TypeArgumentList(arguments))
      .WithTriviaFrom(original);

    // The declared type itself (not a nested argument) may have a target-typed
    // `new()` initializer that an interface can't satisfy.
    var declaration = original.Parent switch
    {
      PropertyDeclarationSyntax p when p.Type == original => p,
      NullableTypeSyntax { Parent: PropertyDeclarationSyntax p } => p,
      _ => null,
    };

    var newRoot = root.TrackNodes(new SyntaxNode?[] { original, declaration }.OfType<SyntaxNode>());
    if (declaration is not null)
    {
      var tracked = newRoot.GetCurrentNode(declaration)!;
      if (tracked.Initializer?.Value is ImplicitObjectCreationExpressionSyntax implicitNew)
        newRoot = newRoot.ReplaceNode(
          implicitNew,
          FixedInitializer(implicitNew, original).WithTriviaFrom(implicitNew)
        );
    }
    newRoot = newRoot.ReplaceNode(newRoot.GetCurrentNode(original)!, replacement);

    return document.WithSyntaxRoot(newRoot);
  }

  /// <summary>
  /// The target-typed <c>new()</c> spelled out with the original collection
  /// type. Not <c>[]</c>: a collection expression typed as an interface is
  /// fixed size, which EF Core owned collections reject when they load.
  /// </summary>
  private static ExpressionSyntax FixedInitializer(
    ImplicitObjectCreationExpressionSyntax implicitNew,
    TypeSyntax original
  ) =>
    SyntaxFactory.ObjectCreationExpression(
      SyntaxFactory.Token(SyntaxKind.NewKeyword).WithTrailingTrivia(SyntaxFactory.Space),
      original.WithoutTrivia(),
      implicitNew.ArgumentList,
      implicitNew.Initializer
    );

  private static SeparatedSyntaxList<TypeSyntax>? GenericArguments(TypeSyntax syntax) =>
    syntax switch
    {
      GenericNameSyntax g => g.TypeArgumentList.Arguments,
      QualifiedNameSyntax { Right: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      _ => null,
    };
}
