using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1419: the catalog item handed to
/// <c>UseRecordedMetadataStorage(sp =&gt; sp.GetRequiredService&lt;StateCatalog&gt;().Metadata)</c>
/// isn't declared <c>.Persistent()</c>.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer follows each value the delegate returns to a catalog
/// property and reads the property's declaration, as FT1414 does: from source
/// when the catalog is in this project, otherwise from the
/// <c>DeclaredCapabilitiesAttribute</c> the generator wrote on the catalog's
/// assembly. A value that isn't a catalog property, or a declaration it can't
/// read, is left to pre-flight (FT3033).
/// </para>
/// <para>
/// The diagnostic carries the same additional location and <c>OptIn</c>
/// property as FT1414, so FT1414's code fix adds <c>.Persistent()</c>.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class RecordedMetadataPersistenceAnalyzer : DiagnosticAnalyzer
{
  private const string ExtensionsMetadataName = "Flowthru.Hosting.FlowthruBuilderExtensions";
  private const string MethodName = "UseRecordedMetadataStorage";
  private const string Persistent = "Persistent";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.RecordedMetadataNotPersistent);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var extensions = start.Compilation.GetTypeByMetadataName(ExtensionsMetadataName);
      var serviceProvider = start.Compilation.GetTypeByMetadataName("System.IServiceProvider");
      if (extensions is null || serviceProvider is null)
        return;
      var attribute = start.Compilation.GetTypeByMetadataName(
        ViewWithoutOptInAnalyzer.AttributeMetadataName
      );
      var exported = new ConcurrentDictionary<
        IAssemblySymbol,
        ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>
      >(SymbolEqualityComparer.Default);
      start.RegisterOperationAction(
        ctx => Analyze(ctx, extensions, serviceProvider, attribute, exported),
        OperationKind.Invocation
      );
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    INamedTypeSymbol extensions,
    INamedTypeSymbol serviceProvider,
    INamedTypeSymbol? attribute,
    ConcurrentDictionary<
      IAssemblySymbol,
      ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>
    > exported
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (
      method.Name != MethodName
      || !SymbolEqualityComparer.Default.Equals(method.ContainingType, extensions)
      || invocation.Arguments.Length < 2
    )
      return;
    var argument = invocation.Arguments[1].Value;
    while (argument is IConversionOperation conversion)
      argument = conversion.Operand;
    if (
      argument is not IDelegateCreationOperation { Target: IAnonymousFunctionOperation function }
      || function.Symbol.Parameters.Length != 1
      || !SymbolEqualityComparer.Default.Equals(function.Symbol.Parameters[0].Type, serviceProvider)
    )
      return;

    foreach (var returned in Returned(function.Body))
    {
      var value = returned;
      while (value is IConversionOperation inner)
        value = inner.Operand;
      if (value is not IPropertyReferenceOperation { Property: var property })
        continue;
      property = property.OriginalDefinition;

      ImmutableArray<string> optIns;
      Location? declaration = null;
      var syntax = property
        .DeclaringSyntaxReferences.Select(r => r.GetSyntax(context.CancellationToken))
        .OfType<PropertyDeclarationSyntax>()
        .Select(p =>
          ItemDeclarationSyntax.Of(p, property, context.Compilation, context.CancellationToken)
        )
        .FirstOrDefault(d => d is not null);
      if (syntax is not null)
      {
        optIns = syntax.OptIns;
        if (!syntax.ViaHelper && context.Compilation.ContainsSyntaxTree(syntax.Of.SyntaxTree))
          declaration = syntax.Of.GetLocation();
      }
      else if (property.DeclaringSyntaxReferences.IsEmpty && attribute is not null)
      {
        var byItem = exported.GetOrAdd(
          property.ContainingAssembly,
          a => ViewWithoutOptInAnalyzer.Exported(a, attribute)
        );
        if (!byItem.TryGetValue((property.ContainingType, property.Name), out optIns))
          continue;
      }
      else
        continue;

      if (optIns.Contains(Persistent))
        continue;
      context.ReportDiagnostic(
        Diagnostic.Create(
          CatalogDiagnostics.RecordedMetadataNotPersistent,
          value.Syntax.GetLocation(),
          declaration is null ? null : new[] { declaration },
          ImmutableDictionary<string, string?>.Empty.Add(
            ViewWithoutOptInAnalyzer.OptInProperty,
            Persistent
          ),
          property.Name
        )
      );
    }
  }

  /// <summary>Every value the function's body returns.</summary>
  private static IEnumerable<IOperation> Returned(IBlockOperation? body) =>
    body is null
      ? Enumerable.Empty<IOperation>()
      : body.Descendants()
        .OfType<IReturnOperation>()
        .Where(r => r.ReturnedValue is not null)
        .Select(r => r.ReturnedValue!);
}
