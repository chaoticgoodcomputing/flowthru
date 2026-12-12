using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1427: an item declaration calls <c>.CheckExists()</c> at <c>Auto</c>,
/// which restates the default: every item runs "should exist" without
/// declaring it. Inside a <c>CheckGroup</c> the call is only redundant when
/// the group's <c>at:</c> is <c>Auto</c> too; otherwise it gives the check the
/// group's timings.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class DefaultBuiltinCheckAnalyzer : DiagnosticAnalyzer
{
  private const int Auto = 64;

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RedundantCheckExists);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var checkAt = start.Compilation.GetTypeByMetadataName(
        CheckTimingAnalyzer.CheckAtMetadataName
      );
      if (checkAt is null)
        return;
      start.RegisterOperationAction(ctx => Analyze(ctx, checkAt), OperationKind.Invocation);
    });
  }

  private static void Analyze(OperationAnalysisContext context, INamedTypeSymbol checkAt)
  {
    var invocation = (IInvocationOperation)context.Operation;
    if (
      invocation.TargetMethod.Name != "CheckExists"
      || !ItemAnchorSymbols.IsAnchor(invocation.TargetMethod.ReturnType)
      || CheckTimingAnalyzer.AtArgument(invocation, checkAt, out _) != Auto
      || invocation.Syntax
        is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access }
    )
      return;
    if (
      CheckTimingAnalyzer.EnclosingGroup(invocation) is { } group
      && CheckTimingAnalyzer.AtArgument(group, checkAt, out _) != Auto
    )
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.RedundantCheckExists,
        Location.Create(
          invocation.Syntax.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Syntax.Span.End)
        ),
        ItemLabel(invocation)
      )
    );
  }

  /// <summary>The label the chain's <c>Item.Of(…)</c> declares; <c>?</c> when it isn't a constant in the chain.</summary>
  internal static string ItemLabel(IInvocationOperation invocation) =>
    CheckTimingAnalyzer
      .Chain(CheckTimingAnalyzer.EnclosingGroup(invocation) ?? invocation)
      .LastOrDefault(call => call.TargetMethod.Name == "Of")
      ?.Arguments.FirstOrDefault()
      ?.Value.ConstantValue
      is { HasValue: true, Value: string label }
      ? label
      : "?";
}
