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
/// Code fix for FT1427: removes a <c>.CheckExists()</c> that restates the
/// default from its chain. Only the call's own text goes, with its line when
/// it sits on one of its own: comments above it stay, above the next call.
/// Run it over a solution with <c>dotnet format analyzers --diagnostics FT1427</c>.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1427RemoveCheckExistsFix)), Shared]
public sealed class Ft1427RemoveCheckExistsFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.RedundantCheckExists.Id);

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
    foreach (var diagnostic in context.Diagnostics)
    {
      if (
        root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
          .AncestorsAndSelf()
          .OfType<InvocationExpressionSyntax>()
          .FirstOrDefault()
        is not { Expression: MemberAccessExpressionSyntax access } call
      )
        continue;
      context.RegisterCodeFix(
        CodeAction.Create(
          title: "Remove .CheckExists() (it is on by default)",
          createChangedDocument: async ct =>
          {
            var text = await context.Document.GetTextAsync(ct).ConfigureAwait(false);
            return context.Document.WithText(
              text.WithChanges(new TextChange(Removed(access, call), string.Empty))
            );
          },
          equivalenceKey: nameof(Ft1427RemoveCheckExistsFix)
        ),
        diagnostic
      );
    }
  }

  /// <summary>
  /// The span to remove: from the <c>.</c> to the closing parenthesis. When the
  /// call starts its own line, the line's indentation and the line break after
  /// it go too, so no blank line is left; anything above it on the dot's
  /// leading trivia (a comment) stays.
  /// </summary>
  private static TextSpan Removed(
    MemberAccessExpressionSyntax access,
    InvocationExpressionSyntax call
  )
  {
    var dot = access.OperatorToken;
    var close = call.ArgumentList.CloseParenToken;
    var leading = dot.LeadingTrivia;
    var startsLine =
      leading.Count == 0
        ? dot.GetPreviousToken().TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia)
        : leading.Last().IsKind(SyntaxKind.WhitespaceTrivia)
          && (
            leading.Count > 1
              ? leading[leading.Count - 2].IsKind(SyntaxKind.EndOfLineTrivia)
              : dot.GetPreviousToken().TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia)
          );
    if (!startsLine)
      return TextSpan.FromBounds(dot.SpanStart, close.Span.End);
    // The call ends the chain on its line (`.CheckExists());`): join what
    // follows onto the line before, unless a comment sits in between.
    if (
      !close.TrailingTrivia.Any(SyntaxKind.EndOfLineTrivia)
      && leading.All(t => t.IsKind(SyntaxKind.WhitespaceTrivia))
    )
      return TextSpan.FromBounds(dot.GetPreviousToken().Span.End, close.FullSpan.End);
    var start =
      leading.Count > 0 && leading.Last().IsKind(SyntaxKind.WhitespaceTrivia)
        ? leading.Last().SpanStart
        : dot.SpanStart;
    return TextSpan.FromBounds(start, close.FullSpan.End);
  }
}
