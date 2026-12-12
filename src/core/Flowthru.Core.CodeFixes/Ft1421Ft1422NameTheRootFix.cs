using System;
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
/// Code fix for FT1421 and FT1422: put local paths on Core's well-known root,
/// <c>LocalRoot.Data</c>, and bind that root where the data root was set.
/// <list type="bullet">
///   <item><c>.AtPath("rel")</c> becomes <c>.OnLocal(LocalRoot.Data).At("rel")</c>.</item>
///   <item><c>flowthru.UseDataRoot(dir)</c> becomes
///     <c>flowthru.BindRoot(LocalRoot.Data, dir)</c>.</item>
///   <item><c>new BindingContext(…, dataRoot: dir)</c> becomes
///     <c>new BindingContext(…).WithRoot(LocalRoot.Data, dir)</c>.</item>
/// </list>
/// Adds <c>using Flowthru.Data.Catalog;</c> where <c>LocalRoot</c> isn't in
/// scope. Fix All rewrites each document in one pass, so
/// <c>dotnet format analyzers --diagnostics FT1421 FT1422</c> migrates a
/// solution.
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1421Ft1422NameTheRootFix)), Shared]
public sealed class Ft1421Ft1422NameTheRootFix : CodeFixProvider
{
  private const string Namespace = "Flowthru.Data.Catalog";
  private const string Root = "LocalRoot.Data";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(
      CatalogDiagnostics.RelativeAtPath.Id,
      CatalogDiagnostics.DataRootRemoved.Id
    );

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => new RewriteEach();

  /// <inheritdoc/>
  public override Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    foreach (var diagnostic in context.Diagnostics)
    {
      var title =
        diagnostic.Id == CatalogDiagnostics.RelativeAtPath.Id
          ? $"Put the path on {Root}"
          : $"Bind {Root} instead";
      context.RegisterCodeFix(
        CodeAction.Create(
          title,
          ct => ApplyAsync(context.Document, new[] { diagnostic }, ct),
          equivalenceKey: nameof(Ft1421Ft1422NameTheRootFix)
        ),
        diagnostic
      );
    }
    return Task.CompletedTask;
  }

  private sealed class RewriteEach : FixAllProvider
  {
    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => FixAllDiagnostics.Scopes;

    public override async Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext)
    {
      var found = await FixAllDiagnostics.InScopeAsync(fixAllContext).ConfigureAwait(false);
      if (found.IsDefaultOrEmpty)
        return null;
      return CodeAction.Create(
        $"Bind {Root} instead",
        async ct =>
        {
          var solution = fixAllContext.Solution;
          foreach (var byDocument in found.GroupBy(f => f.Document.Id))
          {
            var document = solution.GetDocument(byDocument.Key);
            if (document is null)
              continue;
            var changed = await ApplyAsync(
                document,
                byDocument.Select(f => f.Diagnostic).ToList(),
                ct
              )
              .ConfigureAwait(false);
            solution = changed.Project.Solution;
          }
          return solution;
        },
        equivalenceKey: nameof(Ft1421Ft1422NameTheRootFix)
      );
    }
  }

  private static async Task<Document> ApplyAsync(
    Document document,
    IReadOnlyList<Diagnostic> diagnostics,
    CancellationToken ct
  )
  {
    var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
    var text = await document.GetTextAsync(ct).ConfigureAwait(false);
    if (root is not CompilationUnitSyntax unit)
      return document;
    var changes = new List<TextChange>();
    foreach (var diagnostic in diagnostics.Distinct())
    {
      if (Rewrite(root, diagnostic) is { } change)
        changes.Add(change);
    }
    if (changes.Count == 0)
      return document;
    var model = await document.GetSemanticModelAsync(ct).ConfigureAwait(false);
    var position = changes.Min(c => c.Span.Start);
    if (
      model is not null
      && !model
        .LookupNamespacesAndTypes(position, name: "LocalRoot")
        .Any(s => s.ContainingNamespace?.ToDisplayString() == Namespace)
      && UsingInsertion(unit, text, position) is { } usingChange
    )
      changes.Add(usingChange);
    // Rewrites never overlap; the using goes above them all.
    return document.WithText(
      text.WithChanges(changes.OrderBy(c => c.Span.Start).ThenBy(c => c.Span.Length))
    );
  }

  private static TextChange? Rewrite(SyntaxNode root, Diagnostic diagnostic)
  {
    var node = root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
    if (diagnostic.Id == CatalogDiagnostics.RelativeAtPath.Id)
      return
        node.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault()
          is {
            Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "AtPath" } access,
            ArgumentList.Arguments: { Count: 1 } arguments
          } call
        ? new TextChange(
          TextSpan.FromBounds(access.Name.SpanStart, call.Span.End),
          $"OnLocal({Root}).At({arguments[0].ToString()})"
        )
        : null;
    if (
      !diagnostic.Properties.TryGetValue(LocalRootAnalyzer.ShapeProperty, out var shape)
      || shape is null
    )
      return null;
    if (shape == LocalRootAnalyzer.UseDataRootShape)
      return
        node.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault()
          is {
            Expression: MemberAccessExpressionSyntax { Name.Identifier.Text: "UseDataRoot" } access,
            ArgumentList.Arguments: { Count: 1 } arguments
          } call
        ? new TextChange(
          TextSpan.FromBounds(access.Name.SpanStart, call.Span.End),
          $"BindRoot({Root}, {arguments[0].Expression})"
        )
        : null;
    if (
      shape != LocalRootAnalyzer.DataRootArgumentShape
      || node.AncestorsAndSelf().OfType<ArgumentSyntax>().FirstOrDefault()
        is not {
          Parent: ArgumentListSyntax { Parent: ObjectCreationExpressionSyntax creation } list
        } argument
    )
      return null;
    var without = creation.WithArgumentList(list.WithArguments(list.Arguments.Remove(argument)));
    return new TextChange(
      creation.Span,
      $"{without.WithoutTrivia().ToFullString()}.WithRoot({Root}, {argument.Expression})"
    );
  }

  /// <summary>
  /// <c>using Flowthru.Data.Catalog;</c>, inserted among the usings that
  /// scope <paramref name="position"/> (the file's, or its namespace's), in
  /// order where they're ordered, else after the last; at the top of a file
  /// with none.
  /// </summary>
  private static TextChange? UsingInsertion(
    CompilationUnitSyntax unit,
    SourceText text,
    int position
  )
  {
    var namespaceUsings = unit.DescendantNodes()
      .OfType<BaseNamespaceDeclarationSyntax>()
      .Where(n => n.Span.Contains(position) && n.Usings.Count > 0)
      .Select(n => n.Usings)
      .LastOrDefault();
    var usings = unit.Usings.Count > 0 ? unit.Usings : namespaceUsings;
    const string directive = "using " + Namespace + ";";
    if (usings.Count == 0)
      return new TextChange(new TextSpan(0, 0), directive + Environment.NewLine);
    var plain = usings
      .Where(u =>
        u.Alias is null
        && u.StaticKeyword.IsKind(SyntaxKind.None)
        && u.GlobalKeyword.IsKind(SyntaxKind.None)
      )
      .ToList();
    var before = plain.FirstOrDefault(u =>
      string.CompareOrdinal(u.Name?.ToString(), Namespace) > 0
      && !(u.Name?.ToString() ?? "").StartsWith("System", StringComparison.Ordinal)
    );
    var anchor = before ?? usings.Last();
    var line = text.Lines.GetLineFromPosition(anchor.SpanStart);
    var indent = text.ToString(TextSpan.FromBounds(line.Start, anchor.SpanStart));
    var newline =
      line.EndIncludingLineBreak > line.End
        ? text.ToString(TextSpan.FromBounds(line.End, line.EndIncludingLineBreak))
        : Environment.NewLine;
    return before is not null
      ? new TextChange(new TextSpan(line.Start, 0), indent + directive + newline)
      : new TextChange(
        new TextSpan(text.Lines.GetLineFromPosition(anchor.Span.End).EndIncludingLineBreak, 0),
        indent + directive + newline
      );
  }
}
