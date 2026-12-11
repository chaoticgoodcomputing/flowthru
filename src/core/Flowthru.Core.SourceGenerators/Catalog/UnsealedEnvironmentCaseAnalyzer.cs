using System.Collections.Immutable;
using System.Linq;
using Flowthru.Core.SourceGenerators.Algebra;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1413: a case of a closed environment type (one implementing
/// <c>IClosedEnvironment</c>) that isn't sealed.
/// </summary>
/// <remarks>
/// The cases are <see cref="ClosedSum.Cases"/>, the set FT0001 checks
/// switches against and <c>CatalogAbstract&lt;TEnv&gt;</c> selects from, so
/// an unsealed case is still handled correctly. The warning is about the
/// shape: a case another nested case derives from is left alone, because
/// sealing it wouldn't compile.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class UnsealedEnvironmentCaseAnalyzer : DiagnosticAnalyzer
{
  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.UnsealedEnvironmentCase);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSymbolAction(Analyze, SymbolKind.NamedType);
  }

  private static void Analyze(SymbolAnalysisContext context)
  {
    var environment = (INamedTypeSymbol)context.Symbol;
    if (!ClosedSum.IsEnvironment(environment))
      return;

    var nested = environment.GetTypeMembers();
    foreach (var @case in ClosedSum.Cases(environment))
    {
      if (@case.IsSealed || nested.Any(t => DerivesDirectlyFrom(t, @case)))
        continue;
      context.ReportDiagnostic(
        Diagnostic.Create(
          CatalogDiagnostics.UnsealedEnvironmentCase,
          @case.Locations.FirstOrDefault() ?? Location.None,
          @case.Name,
          environment.Name
        )
      );
    }
  }

  private static bool DerivesDirectlyFrom(INamedTypeSymbol type, INamedTypeSymbol @base) =>
    SymbolEqualityComparer.Default.Equals(type.BaseType?.OriginalDefinition, @base);
}
