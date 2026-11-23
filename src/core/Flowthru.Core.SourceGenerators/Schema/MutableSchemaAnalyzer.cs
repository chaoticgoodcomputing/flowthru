using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Schema;

/// <summary>
/// Emits <c>FT1005</c> when a <c>[FlowthruSchema]</c> type's property has a
/// <c>set</c> accessor. ADR 0012: checks and steps share loaded data, so a
/// mutable schema would let a check, or a downstream step, change what the
/// others see.
/// </summary>
/// <remarks>
/// ADR 0012 also rules out mutable collection types (<c>List&lt;T&gt;</c>,
/// arrays, dictionaries). This analyzer doesn't report them yet: the Python
/// extension's Arrow marshaller supports <c>List&lt;T&gt;</c> and <c>T[]</c>
/// but not the read-only collection types, so schemas shared with Python
/// steps can't move off them until it does.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MutableSchemaAnalyzer : DiagnosticAnalyzer
{
  private const string AttributeFullName = "Flowthru.Data.Schema.FlowthruSchemaAttribute";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(SchemaGeneratorDiagnostics.MutableSchema);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSymbolAction(AnalyzeType, SymbolKind.NamedType);
  }

  private static void AnalyzeType(SymbolAnalysisContext context)
  {
    var type = (INamedTypeSymbol)context.Symbol;
    if (!type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == AttributeFullName))
      return;

    foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
    {
      if (
        property.DeclaredAccessibility != Accessibility.Public
        || property.IsStatic
        || property.IsImplicitlyDeclared
        || property.SetMethod is not { IsInitOnly: false } setMethod
      )
        continue;

      var setter = setMethod
        .DeclaringSyntaxReferences.FirstOrDefault()
        ?.GetSyntax(context.CancellationToken);
      context.ReportDiagnostic(
        Diagnostic.Create(
          SchemaGeneratorDiagnostics.MutableSchema,
          setter is AccessorDeclarationSyntax accessor
            ? accessor.Keyword.GetLocation()
            : property.Locations.FirstOrDefault() ?? Location.None,
          type.Name,
          property.Name
        )
      );
    }
  }
}
