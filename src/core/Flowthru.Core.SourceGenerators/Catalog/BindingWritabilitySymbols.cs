using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Whether a declaration's <c>.Bind(…)</c> can be written, judged from the
/// static type of each binding its delegate returns: the binding's format
/// half must be an <c>IWritableFormat</c> and its medium half an
/// <c>IWritableMedium</c>. A store fills both halves itself.
/// </summary>
/// <remarks>
/// Only a concrete half's type is judged. A delegate arm typed as a bare
/// <c>IBinding&lt;T&gt;</c> (a memory binding, or a helper that returns the
/// interface), or a half that is an interface or a type parameter, says
/// nothing, and pre-flight judges the bound item instead.
/// </remarks>
internal static class BindingWritabilitySymbols
{
  private const string CatalogNamespace = "Flowthru.Data.Catalog";

  /// <summary>Metadata name of the format half's write marker.</summary>
  public const string WritableFormatMetadataName = "Flowthru.Data.Catalog.IWritableFormat";

  /// <summary>Metadata name of the medium half's write marker.</summary>
  public const string WritableMediumMetadataName = "Flowthru.Data.Catalog.IWritableMedium";

  /// <summary>
  /// Why <paramref name="bind"/> can't be written in at least one of its
  /// arms, or <c>null</c> when every arm it can judge can be written (or it
  /// isn't Flowthru's <c>Bind</c>). <paramref name="model"/> is the semantic
  /// model of <paramref name="bind"/>'s own tree.
  /// </summary>
  public static string? Reason(
    SemanticModel model,
    InvocationExpressionSyntax bind,
    CancellationToken cancellationToken
  )
  {
    var format = model.Compilation.GetTypeByMetadataName(WritableFormatMetadataName);
    var medium = model.Compilation.GetTypeByMetadataName(WritableMediumMetadataName);
    if (format is null || medium is null)
      return null;
    var info = model.GetSymbolInfo(bind, cancellationToken);
    if (
      (info.Symbol ?? info.CandidateSymbols.FirstOrDefault())
        is not IMethodSymbol { Name: "Bind" } method
      || method.ContainingNamespace?.ToDisplayString() != CatalogNamespace
      || bind.ArgumentList.Arguments.LastOrDefault()?.Expression
        is not AnonymousFunctionExpressionSyntax lambda
    )
      return null;

    var arms = Arms(lambda).ToList();
    foreach (var arm in arms)
    {
      var type = model.GetTypeInfo(arm, cancellationToken).Type;
      if (Unwritable(type, format, medium) is not { } reason)
        continue;
      return arms.Count > 1 ? $"{reason}, in the arm '{Abbreviate(arm)}'" : reason;
    }
    return null;
  }

  /// <summary>
  /// Why a binding of static type <paramref name="type"/> can't be written,
  /// or <c>null</c> when it can or its type doesn't say.
  /// </summary>
  public static string? Unwritable(
    ITypeSymbol? type,
    INamedTypeSymbol writableFormat,
    INamedTypeSymbol writableMedium
  )
  {
    if (type is null)
      return null;
    var halves = (
      type is INamedTypeSymbol self ? new[] { self } : Enumerable.Empty<INamedTypeSymbol>()
    )
      .Concat(type.AllInterfaces)
      .FirstOrDefault(i =>
        i.OriginalDefinition is { Name: "IBinding", Arity: 3 } definition
        && definition.ContainingNamespace?.ToDisplayString() == CatalogNamespace
      );
    if (halves is null)
      return null;
    var formatHalf = halves.TypeArguments[1];
    var mediumHalf = halves.TypeArguments[2];
    if (SymbolEqualityComparer.Default.Equals(formatHalf, mediumHalf))
      return
        Concrete(formatHalf)
        && !(Implements(formatHalf, writableFormat) && Implements(formatHalf, writableMedium))
        ? $"its store, {formatHalf.Name}, can only be read"
        : null;
    if (Concrete(formatHalf) && !Implements(formatHalf, writableFormat))
      return $"its format half, {formatHalf.Name}, can only be read";
    if (Concrete(mediumHalf) && !Implements(mediumHalf, writableMedium))
      return $"its medium half, {mediumHalf.Name}, can only be read";
    return null;
  }

  /// <summary>The expressions <paramref name="lambda"/> can return.</summary>
  private static IEnumerable<ExpressionSyntax> Arms(AnonymousFunctionExpressionSyntax lambda)
  {
    if (lambda.ExpressionBody is { } expression)
      return Branches(expression);
    if (lambda.Block is { } block)
      return block
        .DescendantNodes(n =>
          n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax
        )
        .OfType<ReturnStatementSyntax>()
        .Where(r => r.Expression is not null)
        .SelectMany(r => Branches(r.Expression!));
    return Enumerable.Empty<ExpressionSyntax>();
  }

  private static IEnumerable<ExpressionSyntax> Branches(ExpressionSyntax expression)
  {
    while (expression is ParenthesizedExpressionSyntax parenthesized)
      expression = parenthesized.Expression;
    return expression switch
    {
      SwitchExpressionSyntax @switch => @switch.Arms.SelectMany(a => Branches(a.Expression)),
      ConditionalExpressionSyntax conditional => Branches(conditional.WhenTrue)
        .Concat(Branches(conditional.WhenFalse)),
      _ => new[] { expression },
    };
  }

  private static bool Concrete(ITypeSymbol type) =>
    type.TypeKind is TypeKind.Class or TypeKind.Struct && !type.IsAbstract;

  private static bool Implements(ITypeSymbol type, INamedTypeSymbol marker) =>
    type.AllInterfaces.Any(i => SymbolEqualityComparer.Default.Equals(i, marker));

  private static string Abbreviate(ExpressionSyntax arm)
  {
    var text = string.Join(
      " ",
      arm.ToString().Split((char[]?)null, System.StringSplitOptions.RemoveEmptyEntries)
    );
    return text.Length <= 80 ? text : text.Substring(0, 77) + "...";
  }
}
