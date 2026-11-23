using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Algebra;

/// <summary>
/// Suppresses CS8509 ("the switch expression does not handle all possible
/// values") on a switch over a closed sum that handles every case. C#
/// reports CS8509 on every switch over an abstract record, even a complete
/// one, because it can't know the hierarchy is closed. FT0001
/// (<see cref="ClosedSumExhaustivenessAnalyzer"/>) enforces exhaustiveness
/// instead, so a complete switch needs no <c>_</c> arm (ADR 0011).
/// </summary>
/// <remarks>
/// The suppression applies only when the umbrella type is closed: every
/// constructor it declares is private, so no case can be added outside
/// it. A switch over an open abstract record keeps its CS8509. On .NET 11,
/// closed environment types become C# unions, which the compiler checks
/// itself, and this suppressor retires for them.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ExhaustiveClosedSumSuppressor : DiagnosticSuppressor
{
  /// <summary>Suppression of CS8509 for complete switches over a closed sum.</summary>
  public static readonly SuppressionDescriptor CompleteClosedSumSwitch =
    new(
      id: "FTS0001",
      suppressedDiagnosticId: "CS8509",
      justification: "Every case of the closed sum is handled; FT0001 enforces exhaustiveness."
    );

  /// <inheritdoc/>
  public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions =>
    ImmutableArray.Create(CompleteClosedSumSwitch);

  /// <inheritdoc/>
  public override void ReportSuppressions(SuppressionAnalysisContext context)
  {
    foreach (var diagnostic in context.ReportedDiagnostics)
    {
      var tree = diagnostic.Location.SourceTree;
      if (tree is null)
        continue;

      var node = tree.GetRoot(context.CancellationToken)
        .FindNode(diagnostic.Location.SourceSpan, getInnermostNodeForTie: true);
      var switchSyntax = node.FirstAncestorOrSelf<SwitchExpressionSyntax>();
      if (switchSyntax is null)
        continue;

      var model = context.GetSemanticModel(tree);
      if (
        model.GetOperation(switchSyntax, context.CancellationToken)
          is ISwitchExpressionOperation switchOperation
        && ClosedSum.Analyze(switchOperation) is { Missing.Count: 0 } coverage
        && ClosedSum.IsClosed(coverage.Sum)
      )
      {
        context.ReportSuppression(Suppression.Create(CompleteClosedSumSwitch, diagnostic));
      }
    }
  }
}
