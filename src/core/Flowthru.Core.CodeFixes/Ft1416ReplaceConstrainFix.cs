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
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1416: replace a removed <c>.Constrain(t =&gt; t with { … })</c>
/// with what the analyzer worked out. Restrictions (<c>.ReadOnly()</c>,
/// <c>.MaxWriters(1)</c>, …) take the call's place; opt-ins
/// (<c>.Persistent()</c>, <c>.Streamable()</c>) go right after <c>Item.Of</c>,
/// since an opt-in must come before <c>.Bind</c>. A call that asks for nothing
/// a binding doesn't give is removed.
/// </summary>
/// <remarks>
/// Offered only when the analyzer could rewrite every assignment. Fix All
/// applies each document's edits together and adds an opt-in once per
/// declaration, so <c>dotnet format analyzers --diagnostics FT1416</c>
/// migrates a solution in one pass.
/// </remarks>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1416ReplaceConstrainFix)), Shared]
public sealed class Ft1416ReplaceConstrainFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(CatalogDiagnostics.ConstrainRemoved.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => new ReplaceEach();

  /// <inheritdoc/>
  public override Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var diagnostic = context.Diagnostics.First();
    if (Site(diagnostic) is not { } site)
      return Task.CompletedTask;

    var replacement = site.OptIns + site.Restrictions;
    context.RegisterCodeFix(
      CodeAction.Create(
        title: replacement.Length == 0
          ? "Remove .Constrain(…)"
          : $"Replace .Constrain(…) with {replacement}",
        createChangedSolution: ct =>
          ApplyAsync(context.Document.Project.Solution, new[] { site }, ct),
        equivalenceKey: nameof(Ft1416ReplaceConstrainFix)
      ),
      diagnostic
    );
    return Task.CompletedTask;
  }

  private sealed class ConstrainSite(
    SyntaxTree tree,
    TextSpan constrain,
    TextSpan of,
    string restrictions,
    string optIns
  ) : System.IEquatable<ConstrainSite>
  {
    public SyntaxTree Tree { get; } = tree;
    public TextSpan Constrain { get; } = constrain;
    public TextSpan Of { get; } = of;
    public string Restrictions { get; } = restrictions;
    public string OptIns { get; } = optIns;

    public bool Equals(ConstrainSite? other) =>
      other is not null && Tree == other.Tree && Constrain == other.Constrain;

    public override bool Equals(object? obj) => Equals(obj as ConstrainSite);

    public override int GetHashCode() => Constrain.GetHashCode();
  }

  private static ConstrainSite? Site(Diagnostic diagnostic) =>
    diagnostic.Location is { IsInSource: true, SourceTree: { } tree }
    && diagnostic.AdditionalLocations.FirstOrDefault() is { IsInSource: true } of
    && diagnostic.Properties.TryGetValue(
      ConstrainRemovedAnalyzer.RestrictionsProperty,
      out var restrictions
    )
    && restrictions is not null
    && diagnostic.Properties.TryGetValue(ConstrainRemovedAnalyzer.OptInsProperty, out var optIns)
    && optIns is not null
      ? new ConstrainSite(tree, diagnostic.Location.SourceSpan, of.SourceSpan, restrictions, optIns)
      : null;

  private static async Task<Solution> ApplyAsync(
    Solution solution,
    IEnumerable<ConstrainSite> sites,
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

      var changes = new List<TextChange>();
      foreach (var site in byTree)
      {
        if (
          root.FindNode(site.Constrain, getInnermostNodeForTie: true)
          is not InvocationExpressionSyntax
          {
            Expression: MemberAccessExpressionSyntax access
          } invocation
        )
          continue;
        // With nothing to put back, take the line break before the dot too.
        var start =
          site.Restrictions.Length == 0
            ? access.Expression.Span.End
            : access.OperatorToken.SpanStart;
        changes.Add(
          new TextChange(TextSpan.FromBounds(start, invocation.Span.End), site.Restrictions)
        );
      }
      // One insertion per declaration, each opt-in once.
      foreach (var byOf in byTree.GroupBy(s => s.Of))
      {
        var optIns = string.Concat(byOf.SelectMany(s => Calls(s.OptIns)).Distinct().Select(c => c));
        if (optIns.Length > 0)
          changes.Add(new TextChange(new TextSpan(byOf.Key.End, 0), optIns));
      }
      solution = solution.WithDocumentText(
        document.Id,
        text.WithChanges(changes.OrderBy(c => c.Span.Start).ThenBy(c => c.Span.Length))
      );
    }
    return solution;
  }

  /// <summary>The single calls in <paramref name="chain"/> (<c>.A().B()</c> → <c>.A()</c>, <c>.B()</c>).</summary>
  private static IEnumerable<string> Calls(string chain) =>
    chain.Split(new[] { "()" }, System.StringSplitOptions.RemoveEmptyEntries).Select(c => c + "()");

  private sealed class ReplaceEach : FixAllProvider
  {
    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => FixAllDiagnostics.Scopes;

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
      Task.FromResult<CodeAction?>(
        CodeAction.Create(
          "Replace each .Constrain(…)",
          async ct =>
          {
            var inScope = await FixAllDiagnostics.InScopeAsync(fixAllContext).ConfigureAwait(false);
            return await ApplyAsync(
                fixAllContext.Solution,
                inScope.Select(p => Site(p.Diagnostic)).OfType<ConstrainSite>(),
                ct
              )
              .ConfigureAwait(false);
          },
          nameof(Ft1416ReplaceConstrainFix)
        )
      );
  }
}
