using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Emits <c>FT1401</c> when a call to <c>ItemAnchor&lt;T, TEnv&gt;.Check</c>,
/// the single-value form, has a row item's <c>T = IEnumerable&lt;TRow&gt;</c>.
/// A condition built through the metric builder binds to the dataset
/// extension instead, so any call that reaches the instance method on a row
/// item is plain code over every row (ADR 0012).
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RowItemValueCheckAnalyzer : DiagnosticAnalyzer
{
  internal const string ItemAnchorMetadataName = "Flowthru.Data.Catalog.ItemAnchor`2";
  internal const string CheckMethodName = "Check";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RowItemValueCheck);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var anchor = start.Compilation.GetTypeByMetadataName(ItemAnchorMetadataName);
      if (anchor is null)
        return;
      start.RegisterOperationAction(
        ctx => AnalyzeInvocation(ctx, anchor),
        OperationKind.Invocation
      );
    });
  }

  private static void AnalyzeInvocation(OperationAnalysisContext context, INamedTypeSymbol anchor)
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (
      method.Name != CheckMethodName
      || method.IsStatic
      || !SymbolEqualityComparer.Default.Equals(method.ContainingType?.OriginalDefinition, anchor)
    )
      return;

    if (
      method.ContainingType!.TypeArguments.FirstOrDefault()
      is not INamedTypeSymbol
      {
        OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T,
      } rows
    )
      return;

    var location = invocation.Syntax
      is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member }
      ? member.Name.GetLocation()
      : invocation.Syntax.GetLocation();
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.RowItemValueCheck,
        location,
        rows.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
      )
    );
  }
}
