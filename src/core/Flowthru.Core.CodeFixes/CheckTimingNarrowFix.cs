using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading.Tasks;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.CodeFixes;

/// <summary>
/// Code fix for the explicit timings the engine can't honor.
/// The analyzer computes what the call's own <c>at:</c> should
/// hold (the <c>Keep</c> property) and the fix writes it:
/// <list type="bullet">
///   <item>FT1402: a dataset check's sample becomes the full tier.</item>
///   <item>FT1403: write timings on a read-only item are dropped.</item>
///   <item>FT1404: a resource check keeps only pre-flight and on-demand.</item>
///   <item>FT1408: an observation does both of FT1402's and FT1403's.</item>
///   <item>FT1409: a grouped check drops its own <c>at:</c> and runs at the group's.</item>
///   <item>FT1428: timings <c>Auto</c> derives become <c>CheckAt.Auto</c>.</item>
/// </list>
/// With nothing left, <c>at:</c> goes (or becomes <c>CheckAt.Auto</c> where
/// the parameter is required, as on <c>CheckGroup</c>).
/// </summary>
[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(CheckTimingNarrowFix)), Shared]
public sealed class CheckTimingNarrowFix : CodeFixProvider
{
  /// <inheritdoc/>
  public override ImmutableArray<string> FixableDiagnosticIds =>
    ImmutableArray.Create(
      CatalogDiagnostics.SampledDatasetCheck.Id,
      CatalogDiagnostics.WriteTimingOnReadOnlyItem.Id,
      CatalogDiagnostics.ResourceCheckTiming.Id,
      CatalogDiagnostics.ObservationTiming.Id,
      CatalogDiagnostics.GroupedCheckSharesNoTiming.Id,
      CatalogDiagnostics.RestatedAutoTimings.Id
    );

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
        !diagnostic.Properties.TryGetValue("Keep", out var keepText)
        || !int.TryParse(keepText, out var keep)
        || root.FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true)
          .AncestorsAndSelf()
          .OfType<ArgumentSyntax>()
          .FirstOrDefault()
          is not { Parent: ArgumentListSyntax } argument
      )
        continue;
      var required = diagnostic.Properties.ContainsKey("AtRequired");

      context.RegisterCodeFix(
        CodeAction.Create(
          title: Title(diagnostic.Id, keep),
          createChangedDocument: _ =>
            Task.FromResult(
              context.Document.WithSyntaxRoot(CheckAtSyntax.Narrow(root, argument, keep, required))
            ),
          equivalenceKey: nameof(CheckTimingNarrowFix) + "." + diagnostic.Id
        ),
        diagnostic
      );
    }
  }

  private static string Title(string id, int keep) =>
    id switch
    {
      "FT1402" => "Check the full dataset at pre-flight (PreFlightFull)",
      "FT1409" => "Remove at: (run at the group's timings)",
      "FT1428" => "Write the derived timings as CheckAt.Auto",
      _ when (keep & ~64) == 0 => "Remove at: (run at the derived timings)",
      _ => "Keep only the timings it can run at",
    };
}
