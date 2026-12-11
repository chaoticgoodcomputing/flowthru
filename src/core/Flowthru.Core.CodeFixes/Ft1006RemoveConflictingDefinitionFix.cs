using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Flowthru.CodeFixes;
using Flowthru.Core.SourceGenerators.Schema.Column;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for FT1006: removes the <c>Definition = …</c> argument from one
/// of the <c>[FlowthruColumn]</c> declarations that disagree, so the NewType
/// keeps the other's definition.
/// </summary>
/// <remarks>
/// Fix All removes every definition of a NewType but its last (by file path,
/// then position), the one that applying this fix site by site would leave.
/// </remarks>
[
  ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(Ft1006RemoveConflictingDefinitionFix)),
  Shared
]
public sealed class Ft1006RemoveConflictingDefinitionFix : CodeFixProvider
{
  private const string Title = "Remove this Definition (keep the other declaration's)";

  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(ColumnGeneratorDiagnostics.ConflictingDefinition.Id);

  /// <inheritdoc/>
  public override FixAllProvider GetFixAllProvider() => new KeepLastDefinition();

  /// <inheritdoc/>
  public override async Task RegisterCodeFixesAsync(CodeFixContext context)
  {
    var root = await context
      .Document.GetSyntaxRootAsync(context.CancellationToken)
      .ConfigureAwait(false);
    var diagnostic = context.Diagnostics.First();
    if (root is null || DefinitionAt(root, diagnostic) is null)
      return;

    context.RegisterCodeFix(
      CodeAction.Create(
        title: Title,
        createChangedDocument: _ =>
          Task.FromResult(context.Document.WithSyntaxRoot(Remove(root, new[] { diagnostic }))),
        equivalenceKey: nameof(Ft1006RemoveConflictingDefinitionFix)
      ),
      diagnostic
    );
  }

  private static AttributeArgumentSyntax? DefinitionAt(SyntaxNode root, Diagnostic diagnostic) =>
    root.FindNode(diagnostic.Location.SourceSpan)
      .AncestorsAndSelf()
      .OfType<AttributeArgumentSyntax>()
      .FirstOrDefault()
      is { Parent: AttributeArgumentListSyntax } argument
      ? argument
      : null;

  private static SyntaxNode Remove(SyntaxNode root, IEnumerable<Diagnostic> diagnostics)
  {
    var arguments = diagnostics
      .Select(d => DefinitionAt(root, d))
      .OfType<AttributeArgumentSyntax>()
      .Distinct()
      .ToList();
    var lists = arguments.Select(a => (AttributeArgumentListSyntax)a.Parent!).Distinct();
    return root.ReplaceNodes(
      lists,
      (original, rewritten) =>
      {
        var removed = original
          .Arguments.Select((a, i) => (a, i))
          .Where(p => arguments.Contains(p.a))
          .Select(p => p.i)
          .OrderByDescending(i => i);
        var kept = rewritten.Arguments;
        foreach (var index in removed)
          kept = kept.RemoveAt(index);
        return rewritten.WithArguments(kept);
      }
    );
  }

  // The NewType a definition is written for, named as the analyzer names it:
  // the property's namespace and its type syntax, a `?` unwrapped.
  private static (string Namespace, string NewType)? NewTypeOf(
    SyntaxNode root,
    Diagnostic diagnostic
  )
  {
    if (
      DefinitionAt(root, diagnostic)?.FirstAncestorOrSelf<PropertyDeclarationSyntax>()
      is not { } property
    )
      return null;
    var type = property.Type is NullableTypeSyntax nullable ? nullable.ElementType : property.Type;
    var ns = string.Join(
      ".",
      property
        .Ancestors()
        .OfType<BaseNamespaceDeclarationSyntax>()
        .Reverse()
        .Select(n => n.Name.ToString())
    );
    return (ns, type.ToString());
  }

  private sealed class KeepLastDefinition : FixAllProvider
  {
    public override IEnumerable<FixAllScope> GetSupportedFixAllScopes() => FixAllDiagnostics.Scopes;

    public override Task<CodeAction?> GetFixAsync(FixAllContext fixAllContext) =>
      Task.FromResult<CodeAction?>(
        CodeAction.Create(
          Title,
          ct => FixAsync(fixAllContext, ct),
          nameof(Ft1006RemoveConflictingDefinitionFix)
        )
      );

    private static async Task<Solution> FixAsync(FixAllContext context, CancellationToken ct)
    {
      var inScope = await FixAllDiagnostics.InScopeAsync(context).ConfigureAwait(false);

      // The keeper is chosen from the whole project, so every scope agrees.
      var keepers = new HashSet<Diagnostic>();
      foreach (var project in inScope.Select(p => p.Document.Project).Distinct())
      {
        var sites = new List<((string, string) NewType, Diagnostic Diagnostic)>();
        foreach (
          var (document, diagnostic) in await FixAllDiagnostics
            .InProjectAsync(context, project)
            .ConfigureAwait(false)
        )
        {
          var root = await document.GetSyntaxRootAsync(ct).ConfigureAwait(false);
          if (root is not null && NewTypeOf(root, diagnostic) is { } newType)
            sites.Add((newType, diagnostic));
        }
        foreach (var site in sites.GroupBy(s => s.NewType))
          keepers.Add(site.Last().Diagnostic);
      }

      var solution = context.Solution;
      foreach (var byDocument in inScope.GroupBy(p => p.Document.Id))
      {
        var removed = byDocument
          .Select(p => p.Diagnostic)
          .Where(d => !keepers.Any(k => SameSite(k, d)))
          .ToList();
        var document = solution.GetDocument(byDocument.Key);
        if (
          removed.Count == 0
          || document is null
          || await document.GetSyntaxRootAsync(ct).ConfigureAwait(false) is not { } root
        )
          continue;
        solution = solution.WithDocumentSyntaxRoot(document.Id, Remove(root, removed));
      }
      return solution;
    }

    private static bool SameSite(Diagnostic a, Diagnostic b) =>
      a.Location.SourceTree?.FilePath == b.Location.SourceTree?.FilePath
      && a.Location.SourceSpan == b.Location.SourceSpan;
  }
}
