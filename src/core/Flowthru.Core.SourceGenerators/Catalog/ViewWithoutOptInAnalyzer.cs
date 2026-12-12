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
/// <c>Orders</c> is declared without <c>.Streamable()</c>, or
/// <c>Catalog.Orders.Staging()</c> when it is declared without <c>.Staged()</c>.
/// </summary>
/// <remarks>
/// <para>
/// <c>.InPlace()</c> needs one of the in-place opt-ins. When the view is
/// passed straight to a parameter marked <c>[DemandsCapability]</c>, such as a
/// bulk transfer's source, it needs the capability the parameter names.
/// </para>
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

  private const string DemandsMetadataName = "Flowthru.Data.Catalog.DemandsCapabilityAttribute";

  /// <summary>The views and the opt-ins each accepts; any one of them will do.</summary>
  private static readonly ImmutableDictionary<string, ImmutableArray<string>> Views =
    ImmutableDictionary<string, ImmutableArray<string>>
      .Empty.Add("AsStream", ImmutableArray.Create("Streamable"))
      .Add("InPlace", ImmutableArray.Create("ByteAddressable", "BulkExportable", "BulkImportable"))
      .Add("Staging", ImmutableArray.Create("Staged"));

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
      var demands = start.Compilation.GetTypeByMetadataName(DemandsMetadataName);
      var exported = new ConcurrentDictionary<
        IAssemblySymbol,
        ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>
      >(SymbolEqualityComparer.Default);
      start.RegisterOperationAction(
        ctx => Analyze(ctx, extensions, attribute, demands, exported),
        OperationKind.Invocation
      );
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    INamedTypeSymbol extensions,
    INamedTypeSymbol? attribute,
    INamedTypeSymbol? demands,
    ConcurrentDictionary<
      IAssemblySymbol,
      ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>>
    > exported
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    var method = invocation.TargetMethod;
    if (
      !Views.TryGetValue(method.Name, out var accepted)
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
      .Select(p =>
        ItemDeclarationSyntax.Of(p, property, context.Compilation, context.CancellationToken)
      )
      .FirstOrDefault(d => d is not null);
    if (syntax is not null)
    {
      optIns = syntax.OptIns;
      // A helper's Item.Of may build other items too: the fix adds no opt-in there.
      if (!syntax.ViaHelper && context.Compilation.ContainsSyntaxTree(syntax.Of.SyntaxTree))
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

    if (Demanded(invocation, demands) is { } demanded)
      accepted = ImmutableArray.Create(demanded);
    if (accepted.Any(optIns.Contains))
      return;
    // The fix adds an opt-in only when exactly one would do.
    var properties =
      accepted.Length == 1
        ? ImmutableDictionary<string, string?>.Empty.Add(OptInProperty, accepted[0])
        : ImmutableDictionary<string, string?>.Empty;
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.ViewWithoutOptIn,
        invocation.Syntax.GetLocation(),
        declaration is null ? null : new[] { declaration },
        properties,
        property.Name,
        method.Name,
        accepted.Length == 1
          ? $".{accepted[0]}()"
          : "one of "
            + string.Join(", ", accepted.Take(accepted.Length - 1).Select(o => $".{o}()"))
            + $" or .{accepted[accepted.Length - 1]}()"
      )
    );
  }

  /// <summary>
  /// The capability the parameter <paramref name="view"/> is passed straight
  /// to names in its <c>[DemandsCapability]</c>, or <c>null</c>.
  /// </summary>
  private static string? Demanded(IOperation view, INamedTypeSymbol? demands)
  {
    if (demands is null)
      return null;
    var parent = view.Parent;
    while (parent is IConversionOperation)
      parent = parent.Parent;
    return parent is IArgumentOperation { Parameter: { } parameter }
      ? parameter
        .OriginalDefinition.GetAttributes()
        .FirstOrDefault(a => SymbolEqualityComparer.Default.Equals(a.AttributeClass, demands))
        ?.ConstructorArguments.FirstOrDefault()
        .Value as string
      : null;
  }

  /// <summary>
  /// The opt-ins each item of <paramref name="assembly"/>'s catalogs declares,
  /// read from the <c>DeclaredCapabilitiesAttribute</c>s the generator wrote,
  /// keyed by catalog type and property name.
  /// </summary>
  internal static ImmutableDictionary<(ITypeSymbol, string), ImmutableArray<string>> Exported(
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
        .Values.Select(c => c.Value as string)
        .OfType<string>()
        .ToImmutableArray();
    }
    return found.ToImmutable();
  }

  private sealed class ItemKeyComparer
    : System.Collections.Generic.IEqualityComparer<(ITypeSymbol, string)>
  {
    public bool Equals((ITypeSymbol, string) x, (ITypeSymbol, string) y) =>
      SymbolEqualityComparer.Default.Equals(x.Item1, y.Item1) && x.Item2 == y.Item2;

    public int GetHashCode((ITypeSymbol, string) obj) =>
      SymbolEqualityComparer.Default.GetHashCode(obj.Item1) ^ obj.Item2.GetHashCode();
  }
}
