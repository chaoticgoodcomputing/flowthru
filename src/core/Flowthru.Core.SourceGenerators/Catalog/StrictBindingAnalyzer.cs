using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1410: an item declared without <c>.Bind(…)</c> in a catalog that turns on
/// strict mode with <c>protected override bool RequireExplicitBindings =&gt; true</c>
/// (ADR 0011).
/// </summary>
/// <remarks>
/// Only what the build can see is judged: the override must return the
/// literal <c>true</c> (in this catalog or a source base class), and the
/// declared anchor must be written inline as an <c>Item.Of&lt;T&gt;(…)</c>
/// chain. An anchor built elsewhere is left to the runtime check in
/// <c>CatalogAbstract.Declare</c>.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class StrictBindingAnalyzer : DiagnosticAnalyzer
{
  private const string CatalogAbstractMetadataName = "Flowthru.Data.Catalog.CatalogAbstract";
  private const string StrictPropertyName = "RequireExplicitBindings";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.MissingBindInStrictCatalog);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterCompilationStartAction(start =>
    {
      var catalogAbstract = start.Compilation.GetTypeByMetadataName(CatalogAbstractMetadataName);
      var anchor = start.Compilation.GetTypeByMetadataName(
        RowItemValueCheckAnalyzer.ItemAnchorMetadataName
      );
      if (catalogAbstract is null || anchor is null)
        return;
      start.RegisterOperationAction(
        ctx => Analyze(ctx, catalogAbstract, anchor),
        OperationKind.Invocation
      );
    });
  }

  private static void Analyze(
    OperationAnalysisContext context,
    INamedTypeSymbol catalogAbstract,
    INamedTypeSymbol anchor
  )
  {
    var invocation = (IInvocationOperation)context.Operation;
    if (
      invocation.TargetMethod.Name != "Declare"
      || !SymbolEqualityComparer.Default.Equals(
        invocation.TargetMethod.ContainingType?.OriginalDefinition,
        catalogAbstract
      )
      || invocation.Arguments.Length == 0
    )
      return;
    if (!IsStrict(context.ContainingSymbol?.ContainingType, catalogAbstract))
      return;

    var root = UnboundChainRoot(invocation.Arguments[0].Value, anchor);
    if (root is null)
      return;
    var label = root.Arguments.FirstOrDefault()?.Value.ConstantValue
      is { HasValue: true, Value: string s }
      ? s
      : context.ContainingSymbol?.Name ?? "?";
    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.MissingBindInStrictCatalog,
        root.Syntax.GetLocation(),
        label
      )
    );
  }

  /// <summary>
  /// Whether the nearest <c>RequireExplicitBindings</c> override on
  /// <paramref name="type"/> or its bases returns the literal <c>true</c>.
  /// An override the build can't read (metadata, a computed value) counts as
  /// not strict.
  /// </summary>
  private static bool IsStrict(INamedTypeSymbol? type, INamedTypeSymbol catalogAbstract)
  {
    for (var current = type; current is not null; current = current.BaseType)
    {
      if (SymbolEqualityComparer.Default.Equals(current.OriginalDefinition, catalogAbstract))
        return false;
      var property = current
        .GetMembers(StrictPropertyName)
        .OfType<IPropertySymbol>()
        .FirstOrDefault(p => p.IsOverride);
      if (property is null)
        continue;
      return property.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
          is PropertyDeclarationSyntax declaration
        && ReturnsTrue(declaration);
    }
    return false;
  }

  private static bool ReturnsTrue(PropertyDeclarationSyntax declaration)
  {
    var expression = declaration.ExpressionBody?.Expression;
    var getter = declaration.AccessorList?.Accessors.FirstOrDefault(a =>
      a.IsKind(SyntaxKind.GetAccessorDeclaration)
    );
    if (expression is null && getter is not null)
    {
      expression = getter.ExpressionBody?.Expression;
      if (
        expression is null
        && getter.Body is { Statements.Count: 1 } body
        && body.Statements[0] is ReturnStatementSyntax returned
      )
        expression = returned.Expression;
    }
    return expression is LiteralExpressionSyntax literal
      && literal.IsKind(SyntaxKind.TrueLiteralExpression);
  }

  /// <summary>
  /// The <c>Of&lt;T&gt;(…)</c> call that roots <paramref name="value"/>'s
  /// anchor chain when no call in the chain is <c>Bind</c>; <c>null</c> when
  /// the chain binds or isn't written inline.
  /// </summary>
  private static IInvocationOperation? UnboundChainRoot(IOperation value, INamedTypeSymbol anchor)
  {
    var current = value;
    while (true)
    {
      while (current is IConversionOperation conversion)
        current = conversion.Operand;
      if (
        current is not IInvocationOperation call
        || !SymbolEqualityComparer.Default.Equals(
          call.TargetMethod.ReturnType.OriginalDefinition,
          anchor
        )
      )
        return null;
      if (call.TargetMethod.Name == "Bind")
        return null;
      if (call.TargetMethod.Name == "Of")
        return call;
      var receiver =
        call.Instance
        ?? (call.TargetMethod.IsExtensionMethod ? call.Arguments.FirstOrDefault()?.Value : null);
      if (receiver is null)
        return null;
      current = receiver;
    }
  }
}
