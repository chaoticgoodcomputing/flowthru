using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Flowthru.Core.SourceGenerators.Schema.Column;

/// <summary>
/// Emits <c>FT1006</c> on every <c>Definition = …</c> argument when the
/// <c>[FlowthruColumn]</c> declarations of one NewType (same namespace, same
/// name) give it different definitions. <see cref="ColumnNewTypeGenerator"/>
/// would otherwise keep whichever it met first.
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ColumnDefinitionConflictAnalyzer : DiagnosticAnalyzer
{
  private const string AttributeFullName = "Flowthru.Data.Schema.FlowthruColumnAttribute";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(ColumnGeneratorDiagnostics.ConflictingDefinition);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var definitions =
        new ConcurrentBag<(
          string Namespace,
          string NewType,
          string Definition,
          Location Location
        )>();
      start.RegisterSymbolAction(symbol => Collect(symbol, definitions), SymbolKind.Property);
      start.RegisterCompilationEndAction(end => Report(end, definitions));
    });
  }

  private static void Collect(
    SymbolAnalysisContext context,
    ConcurrentBag<(string, string, string, Location)> definitions
  )
  {
    var property = (IPropertySymbol)context.Symbol;
    var attribute = property
      .GetAttributes()
      .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == AttributeFullName);
    if (
      attribute?.ApplicationSyntaxReference?.GetSyntax(context.CancellationToken)
      is not AttributeSyntax syntax
    )
      return;
    var argument = syntax.ArgumentList?.Arguments.FirstOrDefault(a =>
      a.NameEquals?.Name.Identifier.ValueText == "Definition"
    );
    var definition = attribute
      .NamedArguments.Where(a => a.Key == "Definition")
      .Select(a => a.Value.Value as string)
      .FirstOrDefault();
    if (argument is null || string.IsNullOrEmpty(definition))
      return;
    if (
      property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(context.CancellationToken)
      is not PropertyDeclarationSyntax declaration
    )
      return;

    // Named as the generator names it: the property's type syntax, a `?` unwrapped.
    var type = declaration.Type is NullableTypeSyntax nullable
      ? nullable.ElementType
      : declaration.Type;
    var ns = property.ContainingType.ContainingNamespace.IsGlobalNamespace
      ? string.Empty
      : property.ContainingType.ContainingNamespace.ToDisplayString();
    definitions.Add((ns, type.ToString(), definition!, argument.GetLocation()));
  }

  private static void Report(
    CompilationAnalysisContext context,
    ConcurrentBag<(
      string Namespace,
      string NewType,
      string Definition,
      Location Location
    )> definitions
  )
  {
    foreach (var newType in definitions.GroupBy(d => (d.Namespace, d.NewType)))
    {
      var distinct = newType
        .Select(d => d.Definition)
        .Distinct()
        .OrderBy(d => d, System.StringComparer.Ordinal)
        .ToList();
      if (distinct.Count < 2)
        continue;
      var listed = string.Join(", ", distinct.Select(d => $"\"{d}\""));
      foreach (var site in newType)
      {
        context.ReportDiagnostic(
          Diagnostic.Create(
            ColumnGeneratorDiagnostics.ConflictingDefinition,
            site.Location,
            newType.Key.NewType,
            listed
          )
        );
      }
    }
  }
}
