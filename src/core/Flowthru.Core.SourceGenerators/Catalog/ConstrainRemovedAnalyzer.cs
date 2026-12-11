using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// FT1416: an item declaration still calls <c>.Constrain(t =&gt; t with { … })</c>,
/// which is removed. The call no longer binds, so this reports it next to the
/// compiler's error with what replaces it, and gives the code fix the rewrite:
/// the restrictions that replace it in place (<c>.ReadOnly()</c>,
/// <c>.WriteOnly()</c>, <c>.MaxWriters(n)</c>, <c>.MaxReaders(n)</c>) and the
/// opt-ins to add after <c>Item.Of</c> (<c>.Persistent()</c>,
/// <c>.Streamable()</c>).
/// </summary>
/// <remarks>
/// Only a lambda of the form <c>t =&gt; t with { Name = value, … }</c> whose
/// every assignment has a replacement gets a fix. <c>CanAppend = true</c> and
/// <c>IsTransactional = true</c> have none, and neither has a delegate of any
/// other shape: the diagnostic says what to do instead.
/// </remarks>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class ConstrainRemovedAnalyzer : DiagnosticAnalyzer
{
  /// <summary>The diagnostic property holding the restriction calls that replace the call.</summary>
  public const string RestrictionsProperty = "Restrictions";

  /// <summary>The diagnostic property holding the opt-in calls to add after <c>Item.Of</c>.</summary>
  public const string OptInsProperty = "OptIns";

  private const string AnchorPrefix = "Flowthru.Data.Catalog.ItemAnchor<";

  /// <inheritdoc/>
  public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
    ImmutableArray.Create(CatalogDiagnostics.ConstrainRemoved);

  /// <inheritdoc/>
  public override void Initialize(AnalysisContext context)
  {
    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
    context.EnableConcurrentExecution();
    context.RegisterSyntaxNodeAction(Analyze, SyntaxKind.InvocationExpression);
  }

  private static void Analyze(SyntaxNodeAnalysisContext context)
  {
    var invocation = (InvocationExpressionSyntax)context.Node;
    if (
      invocation.Expression
      is not MemberAccessExpressionSyntax { Name.Identifier.Text: "Constrain" } access
    )
      return;
    // A Constrain that binds is someone else's method.
    if (
      context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not null
    )
      return;
    if (
      context.SemanticModel.GetTypeInfo(access.Expression, context.CancellationToken).Type
      is not INamedTypeSymbol anchor
    )
      return;
    var anchorName = anchor.OriginalDefinition.ToDisplayString();
    if (!anchorName.StartsWith(AnchorPrefix, System.StringComparison.Ordinal))
      return;

    var itemOf = ItemOf(access.Expression);
    var label = itemOf?.ArgumentList.Arguments.FirstOrDefault()?.Expression
      is LiteralExpressionSyntax literal
      ? literal.Token.ValueText
      : "?";
    var rows =
      anchor.TypeArguments.FirstOrDefault() is INamedTypeSymbol container
      && container.OriginalDefinition.SpecialType
        == SpecialType.System_Collections_Generic_IEnumerable_T;

    var rewrite = Rewrite(invocation, rows, out var reason);
    var properties = ImmutableDictionary<string, string?>.Empty;
    string detail;
    if (rewrite is { } fix && itemOf is not null)
    {
      properties = properties
        .Add(RestrictionsProperty, fix.Restrictions)
        .Add(OptInsProperty, fix.OptIns);
      var replacement = fix.OptIns + fix.Restrictions;
      detail =
        replacement.Length == 0
          ? "It asks for nothing a binding doesn't already give, so remove it"
          : $"Use {replacement} instead";
    }
    else
      detail =
        (reason ?? "Item.Of(…) isn't in this chain, so the fix can't place the opt-ins.")
        + " Use .ReadOnly(), .WriteOnly(), .MaxWriters(n), .MaxReaders(n), or the "
        + ".Persistent() and .Streamable() opt-ins";

    context.ReportDiagnostic(
      Diagnostic.Create(
        CatalogDiagnostics.ConstrainRemoved,
        Location.Create(
          invocation.SyntaxTree,
          TextSpan.FromBounds(access.Name.SpanStart, invocation.Span.End)
        ),
        itemOf is null ? null : new[] { itemOf.GetLocation() },
        properties,
        label,
        detail
      )
    );
  }

  /// <summary>
  /// The calls that replace <paramref name="invocation"/>, or <c>null</c> with
  /// <paramref name="reason"/> when it can't be rewritten mechanically.
  /// </summary>
  private static (string Restrictions, string OptIns)? Rewrite(
    InvocationExpressionSyntax invocation,
    bool rows,
    out string? reason
  )
  {
    reason = null;
    if (
      invocation.ArgumentList.Arguments.Count != 1
      || invocation.ArgumentList.Arguments[0].Expression is not LambdaExpressionSyntax lambda
      || Parameter(lambda) is not { } parameter
      || lambda.Body
        is not WithExpressionSyntax { Expression: IdentifierNameSyntax receiver } withExpression
      || receiver.Identifier.Text != parameter
    )
    {
      reason = "Only t => t with { … } can be rewritten.";
      return null;
    }

    var restrictions = new List<string>();
    var optIns = new List<string>();
    foreach (var assignment in withExpression.Initializer.Expressions)
    {
      if (
        assignment
        is not AssignmentExpressionSyntax
        {
          Left: IdentifierNameSyntax { Identifier.Text: var name }
        } set
      )
      {
        reason = $"'{assignment}' isn't a trait assignment.";
        return null;
      }
      var value = set.Right;
      bool? flag = value.Kind() switch
      {
        SyntaxKind.TrueLiteralExpression => true,
        SyntaxKind.FalseLiteralExpression => false,
        _ => null,
      };
      switch (name)
      {
        case "WriteCapacity":
          restrictions.Add($".MaxWriters({value})");
          continue;
        case "ReadCapacity":
          restrictions.Add($".MaxReaders({value})");
          continue;
      }
      if (flag is null)
      {
        reason = $"{name} is set to '{value}', not to true or false.";
        return null;
      }
      switch (name, flag.Value)
      {
        case ("CanWrite", false):
          restrictions.Add(".ReadOnly()");
          break;
        case ("CanRead", false):
          restrictions.Add(".WriteOnly()");
          break;
        case ("IsPersistent", true):
          optIns.Add(".Persistent()");
          break;
        case ("CanStream", true) when rows:
          optIns.Add(".Streamable()");
          break;
        case ("CanStream", true):
          reason = "CanStream = true on an item that isn't rows has no replacement.";
          return null;
        case ("CanAppend", true):
          reason = "CanAppend = true has no replacement: the write mode belongs to the binding.";
          return null;
        case ("IsTransactional", true):
          reason =
            "IsTransactional = true has no replacement: a binding whose halves stage already "
            + "writes all-or-nothing, and .Staged() keeps a write out of sight until its checks "
            + "pass.";
          return null;
        case ("CanWrite", true):
        case ("CanRead", true):
        case ("IsPersistent", false):
        case ("CanStream", false):
        case ("CanAppend", false):
        case ("IsTransactional", false):
          // The default, or a lowering nothing reads: drop it.
          break;
        default:
          reason = $"'{name}' isn't a trait.";
          return null;
      }
    }
    if (restrictions.Contains(".ReadOnly()") && restrictions.Contains(".WriteOnly()"))
    {
      reason = "CanWrite = false with CanRead = false leaves the item unusable.";
      return null;
    }
    return (string.Concat(restrictions), string.Concat(optIns));
  }

  private static string? Parameter(LambdaExpressionSyntax lambda) =>
    lambda switch
    {
      SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.Text,
      ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: { Count: 1 } parameters } =>
        parameters[0].Identifier.Text,
      _ => null,
    };

  /// <summary>The <c>Item.Of&lt;T&gt;(…)</c> call that starts the chain, or <c>null</c>.</summary>
  private static InvocationExpressionSyntax? ItemOf(ExpressionSyntax expression)
  {
    var current = expression;
    while (
      current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
    )
    {
      if (
        access.Name.Identifier.Text == "Of"
        && access.Expression
          is IdentifierNameSyntax { Identifier.Text: "Item" }
            or MemberAccessExpressionSyntax { Name.Identifier.Text: "Item" }
      )
        return call;
      current = access.Expression;
    }
    return null;
  }
}
