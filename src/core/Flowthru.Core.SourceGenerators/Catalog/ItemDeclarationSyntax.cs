using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Reads a catalog item's declaration from its property's syntax: the
/// <c>Declare(Item.Of&lt;T&gt;(…)…)</c> chain written inline, and the
/// capability opt-ins and use restrictions it calls. Syntax only, so a
/// generator and an analyzer judge the same declaration the same way.
/// </summary>
internal static class ItemDeclarationSyntax
{
  /// <summary>The restriction that forbids writing the item.</summary>
  public const string ReadOnly = "ReadOnly";

  /// <summary>The restriction that forbids reading the item.</summary>
  public const string WriteOnly = "WriteOnly";

  /// <summary>The use restrictions a chain can call that the analyzers judge steps by.</summary>
  public static readonly ImmutableArray<string> Restrictions = ImmutableArray.Create(
    ReadOnly,
    WriteOnly
  );

  /// <summary>The opt-in methods, by the capability name each records.</summary>
  public static readonly ImmutableArray<string> OptIns = ImmutableArray.Create(
    "Streamable",
    "StreamingSink",
    "Staged",
    "ByteAddressable",
    "BulkExportable",
    "BulkImportable",
    "Persistent",
    "Transient"
  );

  /// <summary>
  /// The declaration on <paramref name="property"/>: the <c>Item.Of</c> call
  /// that starts its chain and the opt-ins the chain calls, in chain order.
  /// <c>null</c> when the property doesn't declare its item inline (no
  /// <c>Declare</c>, or an anchor built elsewhere).
  /// </summary>
  public static Declaration? Of(PropertyDeclarationSyntax property)
  {
    var body =
      property.ExpressionBody?.Expression
      ?? property
        .AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.Text == "get")
        ?.ExpressionBody?.Expression
      ?? property
        .AccessorList?.Accessors.FirstOrDefault(a => a.Keyword.Text == "get")
        ?.Body?.Statements.OfType<ReturnStatementSyntax>()
        .SingleOrDefault()
        ?.Expression;
    if (
      body
        is not InvocationExpressionSyntax
        {
          ArgumentList.Arguments: { Count: > 0 } arguments
        } declare
      || !IsDeclare(declare.Expression)
    )
      return null;

    var optIns = ImmutableArray.CreateBuilder<string>();
    var restrictions = ImmutableArray.CreateBuilder<string>();
    var current = arguments[0].Expression;
    while (
      current is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call
    )
    {
      var name = access.Name.Identifier.Text;
      if (name == "Of" && IsItem(access.Expression))
      {
        optIns.Reverse();
        restrictions.Reverse();
        return new Declaration(call, optIns.ToImmutable(), restrictions.ToImmutable());
      }
      if (OptIns.Contains(name))
        optIns.Add(name);
      if (
        Restrictions.Contains(name)
        && call.ArgumentList.Arguments.Count == 0
        && !restrictions.Contains(name)
      )
        restrictions.Add(name);
      current = access.Expression;
    }
    return null;
  }

  private static bool IsDeclare(ExpressionSyntax expression) =>
    expression switch
    {
      SimpleNameSyntax name => name.Identifier.Text == "Declare",
      MemberAccessExpressionSyntax
      {
        Expression: ThisExpressionSyntax or BaseExpressionSyntax,
        Name: var name,
      } => name.Identifier.Text == "Declare",
      _ => false,
    };

  private static bool IsItem(ExpressionSyntax expression) =>
    expression switch
    {
      IdentifierNameSyntax name => name.Identifier.Text == "Item",
      MemberAccessExpressionSyntax access => access.Name.Identifier.Text == "Item",
      AliasQualifiedNameSyntax alias => alias.Name.Identifier.Text == "Item",
      _ => false,
    };

  /// <summary>An item declaration read from syntax.</summary>
  /// <param name="Of">The <c>Item.Of&lt;T&gt;(label)</c> call that starts the chain.</param>
  /// <param name="OptIns">The capability opt-ins the chain calls, in chain order.</param>
  /// <param name="Restrictions">
  /// The use restrictions (<c>ReadOnly</c>, <c>WriteOnly</c>) the chain calls, in chain order.
  /// </param>
  public sealed record Declaration(
    InvocationExpressionSyntax Of,
    ImmutableArray<string> OptIns,
    ImmutableArray<string> Restrictions
  );
}
