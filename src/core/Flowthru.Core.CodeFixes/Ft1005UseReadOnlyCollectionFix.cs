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
using Microsoft.CodeAnalysis.Formatting;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1005 on a mutable collection type: <c>List&lt;T&gt;</c> (and
/// the other list-shaped collections) becomes <c>IReadOnlyList&lt;T&gt;</c>,
/// <c>T[]</c> becomes <c>ImmutableArray&lt;T&gt;</c> or
/// <c>IReadOnlyList&lt;T&gt;</c>, and a dictionary becomes
/// <c>IReadOnlyDictionary&lt;TKey, TValue&gt;</c>. A target-typed
/// <c>new()</c> initializer, which an interface can't satisfy, becomes
/// <c>[]</c> for a list and an explicit <c>new Dictionary&lt;…&gt;()</c> for a
/// dictionary. Sets get no fix (see FT2010).
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1005UseReadOnlyCollectionFix)),
  Shared
]
public sealed class Ft1005UseReadOnlyCollectionFix : CodeFixProvider
{
  private const string ImmutableNamespace = "System.Collections.Immutable";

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
        Register(context, diagnostic, "ImmutableArray", array, [array.ElementType]);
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
      if (
        tracked.Initializer?.Value is ImplicitObjectCreationExpressionSyntax implicitNew
        && FixedInitializer(implicitNew, original, replacementName) is { } fixedValue
      )
        newRoot = newRoot.ReplaceNode(implicitNew, fixedValue.WithTriviaFrom(implicitNew));
    }
    newRoot = newRoot.ReplaceNode(newRoot.GetCurrentNode(original)!, replacement);

    if (replacementName == "ImmutableArray")
      newRoot = AddUsing(newRoot);

    return document.WithSyntaxRoot(newRoot);
  }

  private static ExpressionSyntax? FixedInitializer(
    ImplicitObjectCreationExpressionSyntax implicitNew,
    TypeSyntax original,
    string replacementName
  )
  {
    if (
      replacementName != "IReadOnlyDictionary"
      && implicitNew.ArgumentList.Arguments.Count == 0
      && implicitNew.Initializer is null
    )
      return SyntaxFactory.CollectionExpression();

    return SyntaxFactory.ObjectCreationExpression(
      SyntaxFactory.Token(SyntaxKind.NewKeyword).WithTrailingTrivia(SyntaxFactory.Space),
      original.WithoutTrivia(),
      implicitNew.ArgumentList,
      implicitNew.Initializer
    );
  }

  /// <summary>
  /// Adds <c>using System.Collections.Immutable;</c> beside the file's other
  /// usings (in the innermost namespace that has some, else at the top) unless
  /// one is already in scope there.
  /// </summary>
  private static SyntaxNode AddUsing(SyntaxNode root)
  {
    if (root is not CompilationUnitSyntax unit)
      return root;

    var namespaceWithUsings = unit.DescendantNodes()
      .OfType<BaseNamespaceDeclarationSyntax>()
      .LastOrDefault(n => n.Usings.Count > 0);
    var usings = namespaceWithUsings?.Usings ?? unit.Usings;

    if (
      unit
        .Usings.Concat(namespaceWithUsings?.Usings ?? default)
        .Any(u => u.Name?.ToString() == ImmutableNamespace)
    )
      return root;

    var directive = SyntaxFactory
      .UsingDirective(SyntaxFactory.ParseName(ImmutableNamespace))
      .WithAdditionalAnnotations(Formatter.Annotation);
    if (usings.Count > 0)
    {
      var last = usings.Last();
      directive = directive
        .WithLeadingTrivia(last.GetLeadingTrivia())
        .WithTrailingTrivia(last.GetTrailingTrivia());
    }
    else
    {
      directive = directive.WithTrailingTrivia(SyntaxFactory.ElasticCarriageReturnLineFeed);
    }

    // System usings first, each group in ordinal order.
    var index = usings
      .TakeWhile(u =>
        u.Name?.ToString() is { } name
        && (name == "System" || name.StartsWith("System.", System.StringComparison.Ordinal))
        && string.CompareOrdinal(name, ImmutableNamespace) < 0
      )
      .Count();
    var updated = usings.Insert(index, directive);

    return namespaceWithUsings is not null
      ? unit.ReplaceNode(namespaceWithUsings, namespaceWithUsings.WithUsings(updated))
      : unit.WithUsings(updated);
  }

  private static SeparatedSyntaxList<TypeSyntax>? GenericArguments(TypeSyntax syntax) =>
    syntax switch
    {
      GenericNameSyntax g => g.TypeArgumentList.Arguments,
      QualifiedNameSyntax { Right: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      AliasQualifiedNameSyntax { Name: GenericNameSyntax g } => g.TypeArgumentList.Arguments,
      _ => null,
    };
}
