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
using Microsoft.CodeAnalysis.Formatting;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1412: give an environment case the public parameterless
/// constructor the host creates it with. A parameterless constructor that
/// isn't public becomes public; a primary constructor loses its parameters,
/// since environment cases carry no dependencies; otherwise an empty public
/// constructor is added.
/// </summary>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1412AddParameterlessConstructorFix)),
  Shared
]
public sealed class Ft1412AddParameterlessConstructorFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.EnvironmentCaseWithoutParameterlessConstructor.Id);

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

    var (title, replacement) = Fix(type);
    context.RegisterCodeFix(
      CodeAction.Create(
        title: title,
        createChangedDocument: _ =>
          Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(type, replacement))),
        equivalenceKey: nameof(Ft1412AddParameterlessConstructorFix)
      ),
      diagnostic
    );
  }

  private static (string Title, TypeDeclarationSyntax Replacement) Fix(TypeDeclarationSyntax type)
  {
    var parameterless = type
      .Members.OfType<ConstructorDeclarationSyntax>()
      .FirstOrDefault(c =>
        c.ParameterList.Parameters.Count == 0 && !c.Modifiers.Any(SyntaxKind.StaticKeyword)
      );
    if (parameterless is not null)
      return (
        "Make the constructor public",
        type.ReplaceNode(parameterless, MakePublic(parameterless))
      );

    if (type.ParameterList is { } parameters)
      return (
        "Remove the case's parameters",
        type.WithParameterList(null)
          .WithIdentifier(type.Identifier.WithTrailingTrivia(parameters.GetTrailingTrivia()))
      );

    var constructor = SyntaxFactory
      .ConstructorDeclaration(type.Identifier.WithoutTrivia())
      .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
      .WithBody(SyntaxFactory.Block())
      .WithAdditionalAnnotations(Formatter.Annotation);
    return (
      "Add a public parameterless constructor",
      type.WithMembers(type.Members.Insert(0, constructor))
    );
  }

  private static ConstructorDeclarationSyntax MakePublic(ConstructorDeclarationSyntax constructor)
  {
    var access = constructor
      .Modifiers.Where(m =>
        m.IsKind(SyntaxKind.PrivateKeyword)
        || m.IsKind(SyntaxKind.ProtectedKeyword)
        || m.IsKind(SyntaxKind.InternalKeyword)
      )
      .ToList();
    var leading = access.Count > 0 ? access[0].LeadingTrivia : constructor.GetLeadingTrivia();
    var trailing =
      access.Count > 0
        ? access[access.Count - 1].TrailingTrivia
        : SyntaxFactory.TriviaList(SyntaxFactory.Space);
    var others = constructor.Modifiers.Where(m => !access.Contains(m));
    var modifiers = SyntaxFactory.TokenList(
      new[] { SyntaxFactory.Token(leading, SyntaxKind.PublicKeyword, trailing) }.Concat(others)
    );
    return access.Count > 0
      ? constructor.WithModifiers(modifiers)
      : constructor.WithoutLeadingTrivia().WithModifiers(modifiers);
  }
}
