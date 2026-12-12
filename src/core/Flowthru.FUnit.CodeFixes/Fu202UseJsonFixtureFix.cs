using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.FUnit.SourceGenerators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.CodeFixes;

/// <summary>
/// Code fix for FU202: replaces a fixture whose format can't hold the item
/// with a <c>[JsonFixture]</c> at the same path with a <c>.json</c>
/// extension. The format's options are dropped; the fixture file itself still
/// has to be converted. Offered only when JSON can hold the item.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Fu202UseJsonFixtureFix)), Shared]
public sealed class Fu202UseJsonFixtureFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds => ImmutableArray.Create("FU202");

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (!diagnostic.Properties.ContainsKey(ItemTestAnalyzer.JsonFixtureHoldsProperty))
      return;
    var attribute = root
      ?.FindNode(diagnostic.Location.SourceSpan)
      .FirstAncestorOrSelf<AttributeSyntax>();
    var path = attribute?.ArgumentList?.Arguments.FirstOrDefault(a => a.NameEquals is null);
    if (root is null || attribute is null || path is null)
      return;

    var json = SyntaxFactory
      .Attribute(
        SyntaxFactory.ParseName("JsonFixture"),
        SyntaxFactory.AttributeArgumentList(
          SyntaxFactory.SingletonSeparatedList(path.WithExpression(JsonPath(path.Expression)))
        )
      )
      .WithTriviaFrom(attribute);

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Use [JsonFixture]",
        createChangedDocument: _ =>
          Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(attribute, json))),
        equivalenceKey: nameof(Fu202UseJsonFixtureFix)
      ),
      diagnostic
    );
  }

  private static ExpressionSyntax JsonPath(ExpressionSyntax path)
  {
    if (path is not LiteralExpressionSyntax { Token.Value: string text })
      return path;
    var slash = text.LastIndexOfAny(new[] { '/', '\\' });
    var dot = text.LastIndexOf('.');
    var json = (dot > slash ? text.Substring(0, dot) : text) + ".json";
    return SyntaxFactory
      .LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(json))
      .WithTriviaFrom(path);
  }
}
