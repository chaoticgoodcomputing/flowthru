using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>
/// A check declared on an item: its label and where the label is written.
/// <paramref name="IsObservation"/> marks an observation (<c>.Observe</c>,
/// ADR 0017), which is read by label like a check but never passes or fails.
/// </summary>
internal sealed record DeclaredCheck(string Label, Location Location, bool IsObservation = false);

/// <summary>
/// Reads the checks a catalog item declares from its property's source:
/// <c>Declare(Item.Of&lt;…&gt;("…").CheckEach(…, label: "…").Check(…))</c>.
/// </summary>
/// <remarks>
/// Attribution is all or nothing. When any check can't be read (its label
/// isn't a constant, or the anchor passes through a method outside Flowthru,
/// such as a helper that adds shared checks), the item is unattributable
/// and the item-test analyzers stay quiet for it; the test run's
/// "did you mean" is the backstop (ADR 0015).
/// </remarks>
internal static class ItemCheckAttribution
{
  private const string CatalogNamespace = "Flowthru.Data.Catalog";

  /// <summary>
  /// The checks <paramref name="item"/> declares, in declaration order, or
  /// <c>null</c> when they can't all be read.
  /// </summary>
  internal static ImmutableArray<DeclaredCheck>? Read(
    IPropertySymbol item,
    Compilation compilation,
    CancellationToken ct
  )
  {
    if (item.DeclaringSyntaxReferences.Length != 1)
      return null;
    if (item.DeclaringSyntaxReferences[0].GetSyntax(ct) is not PropertyDeclarationSyntax property)
      return null;
    var body = Body(property);
    if (body is null)
      return null;

    // The analyzer reads one property's source; asking the compilation for
    // its tree's model is the only way a symbol action gets one.
#pragma warning disable RS1030
    var model = compilation.GetSemanticModel(property.SyntaxTree);
#pragma warning restore RS1030

    var checks = ImmutableArray.CreateBuilder<DeclaredCheck>();
    var startsAtOf = false;
    foreach (var invocation in body.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>())
    {
      if (InsideBind(invocation, body))
        continue;
      if (model.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol method)
        continue;
      if (!IsFlowthru(method, compilation))
      {
        if (TouchesCatalogBuilder(method))
          return null;
        continue;
      }
      if (method.Name == "Of")
      {
        startsAtOf = true;
        continue;
      }
      var label = method.Parameters.FirstOrDefault(p => p.Name == "label");
      if (label is null)
        continue;
      var argument = ArgumentFor(invocation, method, label);
      if (argument is null)
        return null;
      if (model.GetConstantValue(argument, ct) is not { HasValue: true, Value: string text })
        return null;
      checks.Add(new DeclaredCheck(text, argument.GetLocation(), method.Name == "Observe"));
    }
    if (!startsAtOf)
      return null;

    // A fluent chain nests outermost-first; order by position instead.
    return checks.OrderBy(c => c.Location.SourceSpan.Start).ToImmutableArray();
  }

  private static ExpressionSyntax? Body(PropertyDeclarationSyntax property)
  {
    if (property.ExpressionBody is { } arrow)
      return arrow.Expression;
    var getter = property.AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.ValueText == "get");
    if (getter?.ExpressionBody is { } getterArrow)
      return getterArrow.Expression;
    if (
      getter?.Body?.Statements is { Count: 1 } statements
      && statements[0] is ReturnStatementSyntax ret
    )
      return ret.Expression;
    return null;
  }

  // A method outside Flowthru that takes or returns an anchor (or any other
  // catalog builder) may add checks the analyzer can't see.
  private static bool TouchesCatalogBuilder(IMethodSymbol method) =>
    IsCatalogBuilder(method.ReturnType)
    || method.Parameters.Any(p => IsCatalogBuilder(p.Type))
    || (method.ReducedFrom ?? method).Parameters.Any(p => IsCatalogBuilder(p.Type));

  private static bool IsCatalogBuilder(ITypeSymbol type) =>
    type.ContainingNamespace?.ToDisplayString() == CatalogNamespace;

  // Bindings (`.Bind(b => …)`) declare storage, not item checks; resource
  // checks built there aren't evaluated against a fixture.
  private static bool InsideBind(SyntaxNode node, SyntaxNode body)
  {
    foreach (
      var lambda in node.Ancestors().TakeWhile(a => a != body).OfType<LambdaExpressionSyntax>()
    )
    {
      if (
        lambda.Parent
          is ArgumentSyntax
          {
            Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax call }
          }
        && call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Bind" }
      )
        return true;
    }
    return false;
  }

  /// <summary>
  /// True for a method of one of Flowthru's own assemblies. Keyed on the
  /// assembly, not the namespace: a user's helper in a <c>Flowthru.*</c>
  /// namespace is still the user's, and may add checks the analyzer can't see.
  /// </summary>
  private static bool IsFlowthru(IMethodSymbol method, Compilation compilation)
  {
    var assembly = method.ContainingAssembly;
    if (assembly is null || SymbolEqualityComparer.Default.Equals(assembly, compilation.Assembly))
      return false;
    var name = assembly.Name;
    return name is "Flowthru.Core" or "Flowthru.FUnit"
      || name.StartsWith("Flowthru.Extensions.", System.StringComparison.Ordinal);
  }

  private static ExpressionSyntax? ArgumentFor(
    InvocationExpressionSyntax invocation,
    IMethodSymbol method,
    IParameterSymbol parameter
  )
  {
    var arguments = invocation.ArgumentList.Arguments;
    var named = arguments.FirstOrDefault(a =>
      a.NameColon?.Name.Identifier.ValueText == parameter.Name
    );
    if (named is not null)
      return named.Expression;
    // Positional: reduced extension methods drop the `this` parameter.
    var index = method.Parameters.IndexOf(parameter);
    for (var i = 0; i < arguments.Count && i <= index; i++)
    {
      if (arguments[i].NameColon is not null)
        return null;
    }
    return index < arguments.Count ? arguments[index].Expression : null;
  }
}
