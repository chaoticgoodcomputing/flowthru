using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Emits <c>FT1405</c> when a check or observation declaration passes its
/// <c>label</c> positionally. Every argument is named at the call
/// site, and an analyzer enforces at least <c>label:</c>, so the declaration
/// reads as the condition, then the "should" sentence that names it.
/// </summary>
/// <remarks>
/// Covers <c>ItemAnchor&lt;T, TEnv&gt;.Check</c> and <c>.Observe</c>, the
/// <c>ItemAnchorCheckExtensions</c> <c>.Check</c> and <c>.CheckEach</c>, and
/// <c>ResourceChecks&lt;THandle&gt;.Check</c>.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class CheckLabelNamedAnalyzer : DiagnosticAnalyzer
{
  /// <summary>The parameter a check's label must be passed to by name.</summary>
  public const string LabelParameterName = "label";

  private static readonly ImmutableHashSet<string> DeclaringTypes = ImmutableHashSet.Create(
    "Flowthru.Data.Catalog.ItemAnchor`2",
    "Flowthru.Data.Catalog.ItemAnchorCheckExtensions",
    "Flowthru.Data.Quality.ResourceChecks`1"
  );

  private static readonly ImmutableHashSet<string> MethodNames = ImmutableHashSet.Create(
    "Check",
    "CheckEach",
    "Observe"
  );

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.CheckLabelNotNamed);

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
      !MethodNames.Contains(method.Name)
      || method.ContainingType is not { } containing
      || !(
        types.Contains(containing.OriginalDefinition, SymbolEqualityComparer.Default)
        || ItemAnchorSymbols.IsAnchor(containing)
      )
    )
      return;

    var label = invocation.Arguments.FirstOrDefault(a =>
      a.Parameter?.Name == LabelParameterName && a.ArgumentKind == ArgumentKind.Explicit
    );
    if (label?.Syntax is not ArgumentSyntax { NameColon: null } argument)
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(CatalogDiagnostics.CheckLabelNotNamed, argument.GetLocation(), method.Name)
    );
  }
}
