using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1420: an override of <c>CatalogAbstract.BindRecordedMetadata</c> still
/// returns the untyped <c>IBinding&lt;RecordedMetadata&gt;?</c>. Read from
/// the override's declaration, so it reports the compile error the changed
/// return type causes (CS0508) as a diagnostic <c>dotnet format analyzers</c>
/// can fix.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RecordedMetadataBindingAnalyzer : DiagnosticAnalyzer
{
  /// <summary>The hook's name.</summary>
  public const string MethodName = "BindRecordedMetadata";

  private const string CatalogMetadataName = "Flowthru.Data.Catalog.CatalogAbstract";
  private const string BindingMetadataName = "Flowthru.Data.Catalog.IBinding`1";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RecordedMetadataBindingUntyped);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var catalog = start.Compilation.GetTypeByMetadataName(CatalogMetadataName);
      var binding = start.Compilation.GetTypeByMetadataName(BindingMetadataName);
      if (catalog is null || binding is null)
        return;
      start.RegisterSyntaxNodeAction(
        ctx => Analyze(ctx, catalog, binding),
        SyntaxKind.MethodDeclaration
      );
    });
  }

  private static void Analyze(
    SyntaxNodeAnalysisContext context,
    INamedTypeSymbol catalog,
    INamedTypeSymbol binding
  )
  {
    var declaration = (MethodDeclarationSyntax)context.Node;
    if (
      declaration.Identifier.Text != MethodName
      || !declaration.Modifiers.Any(SyntaxKind.OverrideKeyword)
      || context.SemanticModel.GetDeclaredSymbol(declaration, context.CancellationToken)
        is not IMethodSymbol method
      || !DerivesFrom(method.ContainingType, catalog)
      || method.ReturnType is not INamedTypeSymbol returned
      || !SymbolEqualityComparer.Default.Equals(returned.OriginalDefinition, binding)
    )
      return;

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.RecordedMetadataBindingUntyped,
        declaration.ReturnType.GetLocation(),
        method.ContainingType.Name
      )
    );
  }

  private static bool DerivesFrom(INamedTypeSymbol? type, INamedTypeSymbol baseType)
  {
    for (var current = type?.BaseType; current is not null; current = current.BaseType)
    {
      if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, baseType))
        return true;
    }
    return false;
  }
}
