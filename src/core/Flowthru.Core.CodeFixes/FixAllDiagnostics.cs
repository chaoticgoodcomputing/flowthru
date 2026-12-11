using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;

namespace Flowthru.CodeFixes;

/// <summary>
/// The diagnostics a Fix All request covers, for fixes that need them all at
/// once (a fix that edits another document, or picks one site of several to
/// keep) instead of document by document.
/// </summary>
/// <remarks>
/// Also compiled into <c>Flowthru.FUnit.CodeFixes</c> (a linked file).
/// </remarks>
internal static class FixAllDiagnostics
{
  /// <summary>The scopes a whole-request Fix All supports.</summary>
  public static readonly ImmutableArray<FixAllScope> Scopes = ImmutableArray.Create(
    FixAllScope.Document,
    FixAllScope.Project,
    FixAllScope.Solution
  );

  /// <summary>
  /// The source diagnostics in <paramref name="context"/>'s scope, each with its
  /// document, ordered by file path and then position.
  /// </summary>
  public static async Task<ImmutableArray<(Document Document, Diagnostic Diagnostic)>> InScopeAsync(
    FixAllContext context
  )
  {
    var found = new List<(Document, Diagnostic)>();
    switch (context.Scope)
    {
      case FixAllScope.Document when context.Document is { } document:
        found.AddRange(
          (await context.GetDocumentDiagnosticsAsync(document).ConfigureAwait(false)).Select(d =>
            (document, d)
          )
        );
        break;
      case FixAllScope.Project:
        found.AddRange(await InProjectAsync(context, context.Project).ConfigureAwait(false));
        break;
      case FixAllScope.Solution:
        foreach (var project in context.Solution.Projects)
          found.AddRange(await InProjectAsync(context, project).ConfigureAwait(false));
        break;
    }
    return Ordered(found);
  }

  /// <summary>
  /// Every source diagnostic the request fixes in <paramref name="project"/>,
  /// whatever its scope, each with its document, ordered by file path and then
  /// position.
  /// </summary>
  public static async Task<
    ImmutableArray<(Document Document, Diagnostic Diagnostic)>
  > InProjectAsync(FixAllContext context, Project project)
  {
    var diagnostics = await context.GetAllDiagnosticsAsync(project).ConfigureAwait(false);
    return Ordered(
      diagnostics
        .Where(d => d.Location.IsInSource)
        .Select(d => (Document: project.GetDocument(d.Location.SourceTree), Diagnostic: d))
        .Where(p => p.Document is not null)
        .Select(p => (p.Document!, p.Diagnostic))
    );
  }

  private static ImmutableArray<(Document Document, Diagnostic Diagnostic)> Ordered(
    IEnumerable<(Document Document, Diagnostic Diagnostic)> found
  ) =>
    found
      .Where(p => p.Diagnostic.Location.IsInSource)
      .GroupBy(p =>
        (p.Diagnostic.Location.SourceTree, p.Diagnostic.Location.SourceSpan, p.Diagnostic.Id)
      )
      .Select(g => g.First())
      .OrderBy(p => p.Diagnostic.Location.SourceTree!.FilePath, StringComparer.Ordinal)
      .ThenBy(p => p.Diagnostic.Location.SourceSpan.Start)
      .ToImmutableArray();
}
