using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Emits <c>FT1406</c> when an item is declared with a label that isn't a
/// valid configuration key segment. ADR 0011: an item's overrides resolve from
/// <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c>, so a <c>:</c> in the label
/// splits it into two sections, and a <c>__</c> becomes one in environment
/// variables. Either way, no override can reach the item.
/// </summary>
/// <remarks>
/// Covers <c>Item.Of&lt;T&gt;(label)</c> and the environment-aware
/// <c>EnvironmentItem&lt;TEnv&gt;.Of&lt;T&gt;(label)</c>, when the label is a
/// compile-time constant.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ItemLabelConfigurationKeyAnalyzer : DiagnosticAnalyzer
{
  internal const string OfMethodName = "Of";

  private static readonly ImmutableHashSet<string> DeclaringTypes = ImmutableHashSet.Create(
    "Flowthru.Data.Catalog.Item",
    "Flowthru.Data.Catalog.EnvironmentItem`1"
  );

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.ItemLabelNotConfigurationKey);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var types = DeclaringTypes
        .Select(start.Compilation.GetTypeByMetadataName)
        .Where(t => t is not null)
        .Cast<INamedTypeSymbol>()
        .ToImmutableArray();
      if (types.IsEmpty)
        return;
      start.RegisterOperationAction(ctx => Analyze(ctx, types), OperationKind.Invocation);
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    ImmutableArray<INamedTypeSymbol> types
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (
      method.Name != OfMethodName
      || method.ContainingType is not { } containing
      || !types.Contains(containing.OriginalDefinition, SymbolEqualityComparer.Default)
    )
      return;

    var label = invocation.Arguments.FirstOrDefault(a => a.Parameter?.Name == "label");
    if (label?.Value.ConstantValue is not { HasValue: true, Value: string text })
      return;
    if (Problem(text) is not { } problem)
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.ItemLabelNotConfigurationKey,
        label.Syntax.GetLocation(),
        text,
        problem
      )
    );
  }

  /// <summary>
  /// Whether <paramref name="method"/> declares an item from a label:
  /// <c>Item.Of&lt;T&gt;</c> or <c>EnvironmentItem&lt;TEnv&gt;.Of&lt;T&gt;</c>.
  /// </summary>
  public static bool IsItemDeclaration(IMethodSymbol method) =>
    method.Name == OfMethodName
    && method.ContainingType?.OriginalDefinition is { } containing
    && DeclaringTypes.Contains(
      $"{containing.ContainingNamespace.ToDisplayString()}.{containing.MetadataName}"
    );

  /// <summary>
  /// Why <paramref name="label"/> isn't a configuration key segment, or
  /// <c>null</c> when it is.
  /// </summary>
  public static string? Problem(string label)
  {
    if (label.Trim().Length == 0)
      return "it is blank";
    if (label.IndexOf(':') >= 0)
      return "':' separates configuration sections";
    if (label.IndexOf("__", System.StringComparison.Ordinal) >= 0)
      return "'__' separates configuration sections in environment variables";
    if (label.Trim().Length != label.Length)
      return "it starts or ends with whitespace";
    return null;
  }

  /// <summary>
  /// <paramref name="label"/> made into a configuration key segment: section
  /// separators become '.', and surrounding whitespace goes. <c>null</c> when
  /// nothing valid is left.
  /// </summary>
  public static string? Repair(string label)
  {
    var repaired = label.Trim().Replace("__", ".").Replace(':', '.');
    return Problem(repaired) is null ? repaired : null;
  }
}
