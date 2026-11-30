using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1412: a case of a closed environment type (one implementing
/// <c>IClosedEnvironment</c>) with no public parameterless constructor
/// (ADR 0011).
/// </summary>
/// <remarks>
/// A case is what <c>CatalogAbstract&lt;TEnv&gt;.SelectEnvironment(name)</c>
/// can select: a non-abstract class or record nested directly in the
/// environment type and deriving from it. The runtime throw in
/// <c>SelectEnvironment</c> stays for environment types the build can't see.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class EnvironmentCaseConstructorAnalyzer : DiagnosticAnalyzer
{
  private const string ClosedEnvironmentMetadataName = "Flowthru.Data.Catalog.IClosedEnvironment";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.EnvironmentCaseWithoutParameterlessConstructor);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var closed = start.Compilation.GetTypeByMetadataName(ClosedEnvironmentMetadataName);
      if (closed is null)
        return;
      start.RegisterSymbolAction(ctx => Analyze(ctx, closed), SymbolKind.NamedType);
    });
  }

  private static void Analyze(SymbolAnalysisContext context, INamedTypeSymbol closed)
  {
    var type = (INamedTypeSymbol)context.Symbol;
    if (!IsCase(type, closed, out var environment))
      return;
    if (
      type.InstanceConstructors.Any(c =>
        c.Parameters.IsEmpty && c.DeclaredAccessibility == Accessibility.Public
      )
    )
      return;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.EnvironmentCaseWithoutParameterlessConstructor,
        type.Locations.FirstOrDefault() ?? Location.None,
        type.Name,
        environment.Name
      )
    );
  }

  /// <summary>
  /// Whether <paramref name="type"/> is a case of the environment type it's
  /// nested in, as <c>CatalogAbstract&lt;TEnv&gt;</c> enumerates cases.
  /// </summary>
  private static bool IsCase(
    INamedTypeSymbol type,
    INamedTypeSymbol closed,
    out INamedTypeSymbol environment
  )
  {
    environment = type.ContainingType!;
    if (type.TypeKind != TypeKind.Class || type.IsAbstract || environment is null)
      return false;
    if (!environment.AllInterfaces.Contains(closed, SymbolEqualityComparer.Default))
      return false;
    if (environment.TypeKind == TypeKind.Interface)
      return type.AllInterfaces.Contains(environment, SymbolEqualityComparer.Default);
    for (var t = type.BaseType; t is not null; t = t.BaseType)
    {
      if (SymbolEqualityComparer.Default.Equals(t.OriginalDefinition, environment))
        return true;
    }
    return false;
  }
}
