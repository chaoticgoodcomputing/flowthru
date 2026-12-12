using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.CodeFixes;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1414 and FT1419: add the opt-in a view needs (<c>.Streamable()</c> for
/// <c>.AsStream()</c>, or the one an operation demands of an in-place view,
/// such as <c>.BulkImportable()</c>) to the item's declaration, right after
/// its <c>Item.Of</c> call. FT1419 reports recorded metadata handed to
/// <c>UseRecordedMetadataStorage</c> without <c>.Persistent()</c>, which it
/// adds the same way. The declaration is usually in another file than
/// the view. If a binding lacks the capability, the build then says which one.
/// </summary>
/// <remarks>
/// Offered only when the declaration is in the same project, and only when one
/// opt-in would do: a bare <c>.InPlace()</c> could use any of three. Across
/// projects the diagnostic has no declaration to edit. Fix All adds each opt-in once,
/// however many views needed it.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1414AddOptInFix)), Shared]
public sealed class Ft1414AddOptInFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(
      CatalogDiagnostics.ViewWithoutOptIn.Id,
      CatalogDiagnostics.RecordedMetadataNotPersistent.Id
    );

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => new AddEachOptInOnce();

  /// <inheritdoc/>
  public override Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var diagnostic = context.Diagnostics.First();
    if (Site(diagnostic) is not { } site)
      return Task.CompletedTask;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: $"Declare the item .{site.OptIn}()",
        createChangedSolution: ct =>
          ApplyAsync(context.Document.Project.Solution, new[] { site }, ct),
        equivalenceKey: nameof(Ft1414AddOptInFix)
      ),
      diagnostic
    );
    return Task.CompletedTask;
  }

  /// <summary>Where the opt-in goes: the declaration's <c>Item.Of</c> call.</summary>
  private readonly struct OptInSite(SyntaxTree tree, TextSpan of, string optIn)
    : System.IEquatable<OptInSite>
  {
    public SyntaxTree Tree { get; } = tree;
    public TextSpan Of { get; } = of;
    public string OptIn { get; } = optIn;

    public bool Equals(OptInSite other) =>
      Tree == other.Tree && Of == other.Of && OptIn == other.OptIn;

    public override bool Equals(object? obj) => obj is OptInSite other && Equals(other);

    public override int GetHashCode() => Of.GetHashCode() ^ OptIn.GetHashCode();
  }

  private static OptInSite? Site(Diagnostic diagnostic) =>
    diagnostic.AdditionalLocations.FirstOrDefault() is { IsInSource: true, SourceTree: { } tree } of
    && diagnostic.Properties.TryGetValue(ViewWithoutOptInAnalyzer.OptInProperty, out var optIn)
    && optIn is not null
      ? new OptInSite(tree, of.SourceSpan, optIn)
      : (OptInSite?)null;

  private static async Task<Solution> ApplyAsync(
    Solution solution,
    IEnumerable<OptInSite> sites,
    CancellationToken ct
  )
  {
    foreach (var byTree in sites.Distinct().GroupBy(s => s.Tree))
    {
      if (solution.GetDocument(byTree.Key) is not { } document)
        continue;
      var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
      var text = await document.GetTextAsync(ct).ConfigureAwait(false);
      if (root is null)
        continue;
      var changes = byTree
        .Select(site => (site, of: root.FindNode(site.Of, getInnermostNodeForTie: true)))
        .Where(p => p.of is InvocationExpressionSyntax)
        .Select(p => Insertion((InvocationExpressionSyntax)p.of, p.site.OptIn))
        .Distinct()
        .OrderBy(c => c.Span.Start);
      solution = solution.WithDocumentText(document.Id, text.WithChanges(changes));
    }
    return solution;
  }

  /// <summary>
  /// <c>.OptIn()</c> after <paramref name="of"/>, on its own line, indented
  /// like the next call, when the chain's next call starts a line.
  /// </summary>
  private static TextChange Insertion(InvocationExpressionSyntax of, string optIn)
  {
    var call = $".{optIn}()";
    if (
      of.Parent is MemberAccessExpressionSyntax next
      && next.Expression == of
      && of.GetLastToken().TrailingTrivia.LastOrDefault(t => t.IsKind(SyntaxKind.EndOfLineTrivia))
        is { RawKind: not 0 } eol
    )
      call = eol.ToFullString() + next.OperatorToken.LeadingTrivia.ToFullString() + call;
    return new TextChange(new TextSpan(of.Span.End, 0), call);
  }

  private sealed class AddEachOptInOnce : FixAllProvider
  {
    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => FixAllDiagnostics.Scopes;

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
      Task.FromResult<CodeAction?>(
        CodeAction.Create(
          "Declare each item's opt-in",
          async ct =>
          {
            var inScope = await FixAllDiagnostics.InScopeAsync(fixAllContext).ConfigureAwait(false);
            return await ApplyAsync(
                fixAllContext.Solution,
                inScope
                  .Select(p => Site(p.Diagnostic))
                  .Where(s => s.HasValue)
                  .Select(s => s!.Value),
                ct
              )
              .ConfigureAwait(false);
          },
          nameof(Ft1414AddOptInFix)
        )
      );
  }
}
