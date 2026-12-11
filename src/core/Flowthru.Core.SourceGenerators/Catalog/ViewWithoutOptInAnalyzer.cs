using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1414: a capability view on a catalog item whose declaration didn't opt
/// into the capability, such as <c>Catalog.Orders.AsStream()</c> when
/// <c>Orders</c> is declared without <c>.Streamable()</c>.
/// </summary>
/// <remarks>
/// <para>
/// The analyzer follows the view's receiver to the catalog property and reads
/// the property's declaration: from source when the catalog is in this
/// project, otherwise from the <c>DeclaredCapabilitiesAttribute</c> the
/// generator wrote on the catalog's assembly. A receiver that isn't a catalog
/// property, or a declaration it can't read (an anchor built by a helper), is
/// left alone; the view throws when read instead.
/// </para>
/// <para>
/// When the declaration is in this compilation, the diagnostic's additional
/// location is its <c>Item.Of</c> call, where the code fix adds the opt-in.
/// </para>
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ViewWithoutOptInAnalyzer : DiagnosticAnalyzer
{
  private const string ExtensionsMetadataName = "Flowthru.Data.Catalog.CatalogItemExtensions";

  /// <summary>Metadata name of the attribute the generator writes per declared item.</summary>
  internal const string AttributeMetadataName =
    "Flowthru.Data.Catalog.DeclaredCapabilitiesAttribute";

  /// <summary>The diagnostic property naming the opt-in the view needs.</summary>
  public const string OptInProperty = "OptIn";

  /// <summary>The views and the opt-in each needs.</summary>
  private static readonly ImmutableDictionary<string, string> Views = ImmutableDictionary<
    string,
    string
  >.Empty.Add("AsStream", "Streamable");

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.ViewWithoutOptIn);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var extensions = start.Compilation.GetTypeByMetadataName(ExtensionsMetadataName);
      if (extensions is null)
        return;
      var attribute = start.Compilation.GetTypeByMetadataName(AttributeMetadataName);
      var exported =
        new ConcurrentDictionary<IAssemblySymbol, ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>>(
          SymbolEqualityComparer.Default
        );
      start.RegisterOperationAction(
        ctx => Analyze(ctx, extensions, attribute, exported),
        OperationKind.Invocation
      );
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    INamedTypeSymbol extensions,
    INamedTypeSymbol? attribute,
    ConcurrentDictionary<IAssemblySymbol, ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>> exported
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (
      !Views.TryGetValue(method.Name, out var optIn)
      || !SymbolEqualityComparer.Default.Equals(method.ContainingType, extensions)
      || invocation.Arguments.FirstOrDefault()?.Value is not { } receiver
    )
      return;
    while (receiver is IConversionOperation conversion)
      receiver = conversion.Operand;
    if (receiver is not IPropertyReferenceOperation { Property: var property })
      return;
    property = property.OriginalDefinition;

    ImmutableArray<string> optIns;
    Location? declaration = null;
    var syntax = property
      .DeclaringSyntaxReferences.Select(r => r.GetSyntax(context.CancellationToken))
      .OfType<PropertyDeclarationSyntax>()
      .Select(p => ItemDeclarationSyntax.Of(p))
      .FirstOrDefault(d => d is not null);
    if (syntax is not null)
    {
      optIns = syntax.OptIns;
      if (context.Compilation.ContainsSyntaxTree(syntax.Of.SyntaxTree))
        declaration = syntax.Of.GetLocation();
    }
    else if (property.DeclaringSyntaxReferences.IsEmpty && attribute is not null)
    {
      var byItem = exported.GetOrAdd(property.ContainingAssembly, a => Exported(a, attribute));
      if (!byItem.TryGetValue((property.ContainingType, property.Name), out optIns))
        return;
    }
    else
      return;

    if (optIns.Contains(optIn))
      return;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.ViewWithoutOptIn,
        invocation.Syntax.GetLocation(),
        declaration is null ? null : new[] { declaration },
        ImmutableDictionary<string, string?>.Empty.Add(OptInProperty, optIn),
        property.Name,
        method.Name,
        optIn
      )
    );
  }

  private static ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>> Exported(
    IAssemblySymbol assembly,
    INamedTypeSymbol attribute
  )
  {
    var found = ImmutableDictionary.CreateBuilder<(ITypeSymbol, string), ImmutableArray<string>>(
      new ItemKeyComparer()
    );
    foreach (
      var data in assembly
        .GetAttributes()
        .Where(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, attribute))
    )
    {
      var arguments = data.ConstructorArguments;
      if (
        arguments.Length != 3
        || arguments[0].Value is not ITypeSymbol catalog
        || arguments[1].Value is not string property
        || arguments[2].Kind != TypedConstantKind.Array
      )
        continue;
      found[(catalog, property)] = arguments[2]
        .Values        .Select(c => c.Value as string)
        .OfType<string>()
        .ToImmutableArray();
    }
    return found.ToImmutable();
  }

  private sealed class ItemKeyComparer : System.Collections.Generic.IEqualityComparer<(ITypeSymbol, string)>
  {
    public bool Equals((ITypeSymbol, string) x, (ITypeSymbol, string) y) =>
      SymbolEqualityComparer.Default.Equals(x.Item1, y.Item1) && x.Item2 == y.Item2;

    public int GetHashCode((ITypeSymbol, string) obj) =>
      SymbolEqualityComparer.Default.GetHashCode(obj.Item1) ^ obj.Item2.GetHashCode();
  }
}
