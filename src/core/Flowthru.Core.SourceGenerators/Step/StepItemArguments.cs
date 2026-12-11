using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Flowthru.Core.SourceGenerators.Catalog;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.SourceGenerators.Step;

/// <summary>
/// The catalog items a <c>FlowBuilder.AddStep</c> call passes as its
/// <c>inputs:</c> or <c>outputs:</c>, and the use restrictions
/// (<c>.ReadOnly()</c>, <c>.WriteOnly()</c>) their declarations carry. Shared
/// by FT1102 (a read-only item written) and FT1415 (a write-only item read).
/// </summary>
internal static class StepItemArguments
{
  internal const string FlowBuilderFullName = "Flowthru.Flow.FlowBuilder";
  internal const string AddStepMethodName = "AddStep";

  private const string AttributeMetadataName =
    "Flowthru.Data.Catalog.DeclaredCapabilitiesAttribute";

  /// <summary>
  /// The views that are the same item for reading and writing, so a
  /// restriction on the item applies to them (<c>catalog.Orders.AsStream()</c>).
  /// </summary>
  private static readonly ImmutableHashSet<string> Views = ImmutableHashSet.Create(
    "AsStream",
    "InPlace"
  );

  /// <summary>
  /// <c>true</c> when <paramref name="invocation"/> is named <c>AddStep</c>, a
  /// cheap syntactic gate before the semantic model is consulted.
  /// </summary>
  public static bool IsAddStepInvocation(InvocationExpressionSyntax invocation) =>
    invocation.Expression switch
    {
      MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text == AddStepMethodName,
      IdentifierNameSyntax id => id.Identifier.Text == AddStepMethodName,
      _ => false,
    };

  /// <summary>
  /// The resolved <c>FlowBuilder.AddStep</c> overload <paramref name="invocation"/>
  /// calls, or <c>null</c> when it calls some other <c>AddStep</c>.
  /// </summary>
  public static IMethodSymbol? AddStep(
    SemanticModel model,
    InvocationExpressionSyntax invocation,
    CancellationToken cancellationToken
  )
  {
    if (!IsAddStepInvocation(invocation))
      return null;
    var info = model.GetSymbolInfo(invocation, cancellationToken);
    var method =
      info.Symbol as IMethodSymbol
      ?? info.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();
    return
      method is not null
      && method.Name == AddStepMethodName
      && method.ContainingType?.ToDisplayString() == FlowBuilderFullName
      ? method
      : null;
  }

  /// <summary>
  /// The argument passed for <paramref name="parameterName"/>, by name or by
  /// position, or <c>null</c> when the overload has no such parameter.
  /// </summary>
  public static ArgumentSyntax? Argument(
    InvocationExpressionSyntax invocation,
    IMethodSymbol method,
    string parameterName
  )
  {
    var args = invocation.ArgumentList.Arguments;
    var named = args.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == parameterName);
    if (named is not null)
      return named;

    var index = -1;
    for (var i = 0; i < method.Parameters.Length; i++)
    {
      if (method.Parameters[i].Name == parameterName)
      {
        index = i;
        break;
      }
    }
    if (index < 0 || index >= args.Count)
      return null;
    // An earlier named argument shifts positions; don't mis-attribute.
    for (var i = 0; i < index; i++)
    {
      if (args[i].NameColon is not null)
        return null;
    }
    return args[index];
  }

  /// <summary>
  /// Each item expression <paramref name="expression"/> holds: itself, or the
  /// elements of a tuple <c>(a, b)</c>, a collection expression <c>[a, b]</c>
  /// or an array <c>new[] { a, b }</c>, so a buried item gets a precise
  /// squiggle.
  /// </summary>
  public static IEnumerable<ExpressionSyntax> Leaves(ExpressionSyntax expression)
  {
    IEnumerable<ExpressionSyntax>? elements = expression switch
    {
      TupleExpressionSyntax tuple => tuple.Arguments.Select(a => a.Expression),
      CollectionExpressionSyntax collection => collection
        .Elements.OfType<ExpressionElementSyntax>()
        .Select(e => e.Expression),
      ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
      ArrayCreationExpressionSyntax { Initializer: { } initializer } => initializer.Expressions,
      _ => null,
    };
    if (elements is null)
    {
      yield return expression;
      yield break;
    }
    foreach (var element in elements)
    {
      foreach (var leaf in Leaves(element))
        yield return leaf;
    }
  }

  /// <summary>
  /// The catalog property <paramref name="expression"/> names, through any
  /// <c>.AsStream()</c> or <c>.InPlace()</c> view of it; <c>null</c> when it
  /// names something else.
  /// </summary>
  public static IPropertySymbol? Property(
    SemanticModel model,
    ExpressionSyntax expression,
    CancellationToken cancellationToken
  )
  {
    while (
      expression
        is InvocationExpressionSyntax
        {
          Expression: MemberAccessExpressionSyntax view,
          ArgumentList.Arguments.Count: 0,
        }
      && Views.Contains(view.Name.Identifier.Text)
    )
      expression = view.Expression;
    return model.GetSymbolInfo(expression, cancellationToken).Symbol is IPropertySymbol property
      ? property.OriginalDefinition
      : null;
  }

  /// <summary>
  /// <c>true</c> when <paramref name="expression"/> names a catalog item (or a
  /// <c>.AsStream()</c> or <c>.InPlace()</c> view of one) whose declaration
  /// calls <paramref name="restriction"/>. The declaration is read from source
  /// in this compilation, or from the <c>DeclaredCapabilitiesAttribute</c> the
  /// generator wrote on another assembly. <c>false</c> when the declaration
  /// can't be read: pre-flight still catches it.
  /// </summary>
  public static bool Declares(
    SemanticModel model,
    ExpressionSyntax expression,
    string restriction,
    ConcurrentDictionary<
      IAssemblySymbol,
      ImmutableDictionary<(string Catalog, string Property), ImmutableArray<string>>
    > exported,
    CancellationToken cancellationToken
  )
  {
    while (
      expression
        is InvocationExpressionSyntax
        {
          Expression: MemberAccessExpressionSyntax view,
          ArgumentList.Arguments.Count: 0,
        }
      && Views.Contains(view.Name.Identifier.Text)
    )
      expression = view.Expression;

    if (
      model.GetSymbolInfo(expression, cancellationToken).Symbol
      is not IPropertySymbol { OriginalDefinition: var property }
    )
      return false;

    if (!property.DeclaringSyntaxReferences.IsEmpty)
    {
      return property
        .DeclaringSyntaxReferences.Select(r => r.GetSyntax(cancellationToken))
        .OfType<PropertyDeclarationSyntax>()
        .Select(p => ItemDeclarationSyntax.Of(p, property, model.Compilation, cancellationToken))
        .Any(d => d is not null && d.Restrictions.Contains(restriction));
    }

    var byItem = exported.GetOrAdd(property.ContainingAssembly, Exported);
    return byItem.TryGetValue(
        (property.ContainingType.ToDisplayString(), property.Name),
        out var restrictions
      ) && restrictions.Contains(restriction);
  }

  private static ImmutableDictionary<
    (string Catalog, string Property),
    ImmutableArray<string>
  > Exported(IAssemblySymbol assembly)
  {
    var found = ImmutableDictionary.CreateBuilder<
      (string Catalog, string Property),
      ImmutableArray<string>
    >();
    foreach (
      var data in assembly
        .GetAttributes()
        .Where(a => a.AttributeClass?.ToDisplayString() == AttributeMetadataName)
    )
    {
      if (
        data.ConstructorArguments.Length < 2
        || data.ConstructorArguments[0].Value is not ITypeSymbol catalog
        || data.ConstructorArguments[1].Value is not string property
      )
        continue;
      var restrictions = data
        .NamedArguments.Where(n =>
          n.Key == "Restrictions" && n.Value.Kind == TypedConstantKind.Array
        )
        .SelectMany(n => n.Value.Values)
        .Select(v => v.Value as string)
        .OfType<string>()
        .ToImmutableArray();
      found[(catalog.ToDisplayString(), property)] = restrictions;
    }
    return found.ToImmutable();
  }
}
