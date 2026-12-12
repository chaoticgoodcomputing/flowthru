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
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1410: end an unbound item's chain with
/// <c>.Bind(b =&gt; b.Memory())</c>. That is the binding the item was getting
/// implicitly, now written where the author can see it and change it. The fix
/// doesn't copy another item's binding: a store binding names a location, and
/// two items sharing one would overwrite each other.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1410AddBindFix)), Shared]
public sealed class Ft1410AddBindFix : CodeFixProvider
{
  private const string Bind = ".Bind(b => b.Memory())";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.MissingBindInStrictCatalog.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    if (root is null)
      return;

    var diagnostic = context.Diagnostics.First();
    if (
      root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
        .AncestorsAndSelf()
        .OfType<InvocationExpressionSyntax>()
        .FirstOrDefault()
      is not { } of
    )
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: "Bind the item in memory explicitly",
        createChangedDocument: async ct =>
        {
          var text = await context.Document.GetTextAsync(ct).ConfigureAwait(false);
          var chain = OutermostCall(of);
          return context.Document.WithText(
            text.WithChanges(new TextChange(new TextSpan(chain.Span.End, 0), Insertion(chain)))
          );
        },
        equivalenceKey: nameof(Ft1410AddBindFix)
      ),
      diagnostic
    );
  }

  /// <summary>The last call of the fluent chain that starts at <paramref name="call"/>.</summary>
  private static ExpressionSyntax OutermostCall(ExpressionSyntax call)
  {
    var current = call;
    while (
      current.Parent is MemberAccessExpressionSyntax access
      && access.Expression == current
      && access.Parent is InvocationExpressionSyntax next
      && next.Expression == access
    )
      current = next;
    return current;
  }

  /// <summary>
  /// <see cref="Bind"/>, on its own line when the chain's last call already
  /// starts a line, indented like it.
  /// </summary>
  private static string Insertion(ExpressionSyntax chain)
  {
    if (
      chain is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
      || !StartsLine(access.OperatorToken)
    )
      return Bind;
    var newline = access
      .OperatorToken.GetPreviousToken()
      .TrailingTrivia.LastOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia))
      .ToFullString()
      is { Length: > 0 } eol
      ? eol
      : "\n";
    return newline + access.OperatorToken.LeadingTrivia.ToFullString() + Bind;
  }

  private static bool StartsLine(SyntaxToken token) =>
    token.GetPreviousToken().TrailingTrivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
}
